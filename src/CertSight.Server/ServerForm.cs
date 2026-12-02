using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.ServiceProcess;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Monitoring;
using CertSight.Server.Ui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CertSight.Server;

internal sealed class ServerForm : Form
{
    private const int HistoryLength = 60;
    private static readonly TimeSpan _refreshInterval = TimeSpan.FromSeconds(5);

    private readonly Panel _host = new()
    {
        Dock = DockStyle.Fill,
        AutoScroll = true,
        BackColor = Theme.Background,
        Padding = new Padding(28, 4, 28, 16),
    };
    private readonly Label _pageTitle = new() { AutoSize = true, Font = Theme.Title, ForeColor = Theme.Ink, Margin = new Padding(0) };
    private readonly Label _pageSubtitle = new() { AutoSize = true, Font = Theme.Body, ForeColor = Theme.Muted, Margin = new Padding(0, 2, 0, 0) };
    private readonly Label _feedback = new()
    {
        Dock = DockStyle.Fill,
        Font = Theme.Small,
        ForeColor = Theme.Muted,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(24, 0, 0, 0),
        Text = "Prêt.",
    };
    private readonly List<(NavButton Button, Control Page, string Title, string Subtitle)> _pages = [];
    private readonly TableLayoutPanel _navigation = new()
    {
        ColumnCount = 1,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Dock = DockStyle.Top,
        BackColor = Theme.Sidebar,
    };
    private readonly Badge _live = new("Connexion…");
    private readonly Button _liveToggle = Theme.Button("Suspendre");
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = (int)_refreshInterval.TotalMilliseconds };
    private readonly ServerMonitor _monitor = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly Icon? _icon = Theme.LoadIcon();

    private readonly MetricHistory _webCpu = new(HistoryLength);
    private readonly MetricHistory _workerCpu = new(HistoryLength);
    private readonly MetricHistory _memory = new(HistoryLength);
    private readonly MetricHistory _latency = new(HistoryLength);
    private readonly List<Sparkline> _charts = [];
    private readonly StatTile _webTile = new("Service Web");
    private readonly StatTile _workerServiceTile = new("Service Worker");
    private readonly StatTile _workerTile = new("Activité du Worker");
    private readonly StatTile _databaseTile = new("Base de données");
    private readonly StatTile _pendingTile = new("Contrôles en attente");
    private readonly StatTile _cycleTile = new("Dernier cycle");
    private readonly StatTile _sizeTile = new("Taille de la base");
    private readonly StatTile _migrationsTile = new("Migrations en attente");
    private readonly KeyValueList _workerDetails = new();
    private readonly KeyValueList _dataDetails = new();
    private readonly Badge _webBadge = new();
    private readonly Badge _workerServiceBadge = new();
    private readonly KeyValueList _webProcess = new();
    private readonly KeyValueList _workerProcess = new();
    private readonly Badge _workerBadge = new();
    private readonly Badge _networkBadge = new();
    private readonly KeyValueList _certificate = new();

    private readonly TextBox _output = Editor(readOnly: true, height: 380);
    private readonly ComboBox _service = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        Font = Theme.Body,
        Width = 220,
        Margin = new Padding(0, 2, 8, 8),
        FlatStyle = FlatStyle.Flat,
    };
    private readonly TextBox _environment = Editor(readOnly: false, height: 320);
    private readonly TextBox _urls = Input();
    private readonly TextBox _hosts = Input("localhost");
    private readonly NumericUpDown _days = new() { Minimum = 1, Maximum = 397, Value = 365, Width = 120, Font = Theme.Body, Margin = new Padding(0, 0, 0, 8) };

    private string? _loadedService;
    private string? _lastError;
    private bool _busy;
    private bool _paused;
    private bool _refreshing;

    public ServerForm()
    {
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "CertSight Serveur — Administration locale";
        Icon = _icon;
        MinimumSize = new Size(1040, 700);
        Size = new Size(1320, 860);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Background;
        Font = Theme.Body;

        AddPage("Tableau de bord", "Statistiques en temps réel de l'installation locale.", "\uE9D9", CreateDashboardPage());
        AddPage("Services", "Services Windows du Web et du Worker.", "\uE770", CreateServicesPage());
        AddPage("Worker", "Ordres transmis au Worker par PostgreSQL.", "\uE895", CreateWorkerPage());
        AddPage("Réseau", "Politique d'accès réseau commune au Web et au Worker.", "\uE968", CreateNetworkPage());
        AddPage("HTTPS", "Certificat local auto-signé du Web.", "\uE72E", CreateCertificatePage());
        AddPage("Configuration", "Configuration technique des services Windows.", "\uE713", CreateConfigurationPage());
        AddPage("Journaux", "Actions de la session et journal Windows Application.", "\uE8A5", CreateLogsPage());

        var content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Background };
        content.Controls.Add(_host);
        content.Controls.Add(CreateHeader());
        Controls.Add(content);
        Controls.Add(CreateStatusBar());
        Controls.Add(CreateSidebar());
        ShowPage(0);
        ResumeLayout(performLayout: true);

        _liveToggle.Click += async (_, _) =>
        {
            _paused = !_paused;
            _liveToggle.Text = _paused ? "Reprendre" : "Suspendre";
            if (_paused)
            {
                _live.Set("Actualisation suspendue", Tone.Neutral);
            }
            else
            {
                await RefreshLiveAsync();
            }
        };
        _timer.Tick += async (_, _) => await RefreshLiveAsync();
        Resize += async (_, _) =>
        {
            if (WindowState != FormWindowState.Minimized && _timer.Enabled)
            {
                await RefreshLiveAsync();
            }
        };
        Shown += async (_, _) =>
        {
            _timer.Start();
            await RefreshLiveAsync();
        };
        FormClosing += (_, e) => e.Cancel = _busy;
        FormClosed += async (_, _) =>
        {
            _timer.Stop();
            await _closing.CancelAsync();
            if (!_refreshing)
            {
                await _monitor.DisposeAsync();
            }
        };
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _closing.Dispose();
            _icon?.Dispose();
        }

        base.Dispose(disposing);
    }

    private TableLayoutPanel CreateDashboardPage()
    {
        var page = Stack();
        page.Controls.Add(Grid(4, _webTile, _workerServiceTile, _workerTile, _databaseTile, _pendingTile, _cycleTile, _sizeTile, _migrationsTile));

        var activity = new Card("Activité en temps réel",
            $"Mesure toutes les {_refreshInterval.TotalSeconds:0} secondes ; les graphiques couvrent les {HistoryLength * _refreshInterval.TotalMinutes:0} dernières minutes.");
        activity.Add(Grid(2,
            Chart("Processeur — Web", _webCpu, Percent, 5, Tone.Accent),
            Chart("Processeur — Worker", _workerCpu, Percent, 5, Tone.Info),
            Chart("Mémoire — Web + Worker", _memory, value => $"{value:0} Mo", 100, Tone.Success),
            Chart("Temps de réponse PostgreSQL", _latency, value => $"{value:0} ms", 20, Tone.Warning)));
        page.Controls.Add(activity);

        var worker = new Card("Worker");
        _workerDetails.Set("État", "En attente des données…");
        worker.Add(_workerDetails);
        var data = new Card("Données de l'installation", "Tous comptes MSP confondus.");
        _dataDetails.Set("Taille de la base", "En attente des données…");
        data.Add(_dataDetails);
        page.Controls.Add(Grid(2, worker, data));
        return page;
    }

    private TableLayoutPanel CreateServicesPage()
    {
        var page = Stack();
        var server = new Card("Serveur CertSight",
            "Démarre ou arrête le Web et le Worker ensemble. Les services continuent de fonctionner après la fermeture de cette application.");
        server.Add(Theme.ButtonRow(
            Action("Démarrer le serveur", ButtonKind.Primary, async () =>
            {
                await ChangeServiceAsync(LocalInstallation.WebService, true);
                await ChangeServiceAsync(LocalInstallation.WorkerService, true);
            }),
            Action("Arrêter le serveur", ButtonKind.Danger, async () =>
            {
                if (Confirm("Arrêter le Web et le Worker pour tous les utilisateurs ?"))
                {
                    await ChangeServiceAsync(LocalInstallation.WorkerService, false);
                    await ChangeServiceAsync(LocalInstallation.WebService, false);
                }
            })));
        page.Controls.Add(server);
        page.Controls.Add(Grid(2,
            ServiceCard(LocalInstallation.WebService, "Web", "Interface des comptes MSP et des administrateurs.", _webBadge, _webProcess),
            ServiceCard(LocalInstallation.WorkerService, "Worker", "Contrôles SSL/TLS, DNS et nom de domaine, alertes et notifications.", _workerServiceBadge, _workerProcess)));
        return page;
    }

    private Card ServiceCard(string name, string title, string description, Badge badge, KeyValueList details)
    {
        var card = new Card(title, description, badge);
        details.Set("Service Windows", name);
        details.Set("Processeur", "—");
        details.Set("Mémoire", "—");
        card.Add(details);
        card.Add(Theme.ButtonRow(
            Action("Démarrer", ButtonKind.Primary, () => ChangeServiceAsync(name, true)),
            Action("Arrêter", ButtonKind.Secondary, async () =>
            {
                if (Confirm($"Arrêter {name} pour tous les utilisateurs ?"))
                {
                    await ChangeServiceAsync(name, false);
                }
            }),
            Action("Redémarrer", ButtonKind.Secondary, async () =>
            {
                if (Confirm($"Redémarrer {name} ? Les opérations en cours seront interrompues."))
                {
                    await ChangeServiceAsync(name, false);
                    await ChangeServiceAsync(name, true);
                }
            })));
        return card;
    }

    private TableLayoutPanel CreateWorkerPage()
    {
        var page = Stack();
        var orders = new Card("Ordres au Worker",
            "Ordres partagés par tous les MSP, transmis par PostgreSQL. Le Worker doit être démarré ; son état détaillé figure sur le tableau de bord.",
            _workerBadge);
        orders.Add(Theme.ButtonRow(
            WorkerAction("Lancer un cycle", ButtonKind.Primary, control => control.RequestCycleAsync(null, CancellationToken.None)),
            WorkerAction("Mettre en pause", ButtonKind.Secondary, control => control.PauseAsync(null, CancellationToken.None)),
            WorkerAction("Reprendre", ButtonKind.Secondary, control => control.ResumeAsync(null, CancellationToken.None))));
        page.Controls.Add(orders);

        var retention = new Card("Rétention de l'historique",
            "Applique immédiatement la rétention de tous les comptes MSP. Cette suppression est irréversible.");
        retention.Add(Theme.ButtonRow(WorkerAction("Purger l'historique", ButtonKind.Danger, async control =>
        {
            if (Confirm("Appliquer immédiatement la rétention de tous les comptes MSP ? Cette suppression est irréversible."))
            {
                await control.RequestPruneAsync(null, CancellationToken.None);
            }
        })));
        page.Controls.Add(retention);
        return page;
    }

    private TableLayoutPanel CreateNetworkPage()
    {
        var page = Stack();
        var card = new Card("Accès aux réseaux privés",
            "La garde anti-SSRF reste active. Autoriser l'accès privé expose les réseaux internes à tous les comptes MSP.",
            _networkBadge);
        card.Add(Theme.ButtonRow(
            Action("Bloquer les réseaux privés", ButtonKind.Primary, () => SetPrivateAddressesAsync(false)),
            Action("Autoriser les réseaux privés", ButtonKind.Danger, async () =>
            {
                if (Confirm("Je comprends que tous les MSP pourront joindre les adresses privées et réservées. Autoriser cet accès ?"))
                {
                    await SetPrivateAddressesAsync(true);
                }
            })));
        page.Controls.Add(card);
        return page;
    }

    private TableLayoutPanel CreateCertificatePage()
    {
        var page = Stack();
        var current = new Card("Certificat local",
            "Certificat auto-signé LocalHttps uniquement. Les certificats Kestrel/proxy restent gérés au déploiement.");
        _certificate.Set("État", "Non consulté");
        current.Add(_certificate);
        current.Add(Theme.ButtonRow(
            Action("Consulter le certificat", ButtonKind.Secondary, () => WithCertificateAsync(certificate =>
            {
                var status = certificate.GetStatus() ?? throw new InvalidOperationException("Aucun certificat local.");
                _hosts.Text = string.Join(", ", status.Hosts);
                var expired = status.NotAfter < DateTime.Now;
                _certificate.Set("État", expired ? "Expiré" : "Valide", Theme.Of(expired ? Tone.Danger : Tone.Success));
                _certificate.Set("Sujet", status.Subject);
                _certificate.Set("Validité", $"du {status.NotBefore:g} au {status.NotAfter:g}");
                _certificate.Set("Noms (SAN)", string.Join(", ", status.Hosts));
                _certificate.Set("Empreinte SHA-256", status.Thumbprint);
                Write($"Certificat HTTPS consulté : {status.Subject}, expire le {status.NotAfter:g}.");
            }, requireExisting: true)),
            Action("Exporter le certificat public", ButtonKind.Secondary, async () =>
            {
                using var dialog = new SaveFileDialog { Filter = "Certificat public (*.cer)|*.cer", FileName = "certsight-local.cer" };
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    await WithCertificateAsync(certificate => File.WriteAllBytes(dialog.FileName, certificate.ExportPublicCertificate()), requireExisting: true);
                    Write("Certificat public exporté, sans clé privée.");
                }
            })));
        page.Controls.Add(current);

        var renew = new Card("Générer ou renouveler",
            "Arrêter le Web avant tout renouvellement, puis le redémarrer. Réimporter ensuite le certificat public sur les postes de confiance.");
        renew.Add(Field("Noms DNS / IP, séparés par des virgules", _hosts));
        renew.Add(Field("Validité en jours", _days));
        renew.Add(Theme.ButtonRow(Action("Générer / renouveler", ButtonKind.Primary, async () =>
        {
            if (Confirm("Remplacer le certificat local ? Vous devrez réimporter le certificat public sur les postes de confiance."))
            {
                LocalInstallation.RequireStopped(LocalInstallation.WebService);
                var hosts = _hosts.Text;
                var days = (int)_days.Value;
                await WithCertificateAsync(certificate => certificate.Generate(hosts, days, null), requireExisting: false);
                _certificate.Set("État", "Renouvelé — consulter pour le détail", Theme.Of(Tone.Info));
                Write("Certificat enregistré. Redémarrez le Web et actualisez les postes de confiance.");
            }
        })));
        page.Controls.Add(renew);
        return page;
    }

    private TableLayoutPanel CreateConfigurationPage()
    {
        var page = Stack();
        var environment = new Card("Variables d'environnement du service",
            "Prioritaires sur appsettings.json. Secrets visibles : usage local administrateur uniquement. Arrêter le service avant d'enregistrer, "
            + "puis le redémarrer. Une ligne Section__Cle=valeur par variable. Référence : docs/deployment.md §8.");
        _service.Items.AddRange([LocalInstallation.WebService, LocalInstallation.WorkerService]);
        _service.SelectedIndex = 0;
        _service.SelectedIndexChanged += (_, _) =>
        {
            _environment.Clear();
            _loadedService = null;
        };
        environment.Add(Theme.ButtonRow(
            _service,
            Action("Charger", ButtonKind.Secondary, () =>
            {
                _environment.Lines = LocalInstallation.ReadEnvironment(SelectedService);
                _loadedService = SelectedService;
                return Task.CompletedTask;
            }),
            Action("Enregistrer", ButtonKind.Primary, () =>
            {
                if (_loadedService != SelectedService)
                {
                    throw new InvalidOperationException("Chargez la configuration du service avant de la modifier.");
                }

                if (Confirm($"Remplacer la configuration de {SelectedService} ? Une erreur peut empêcher son démarrage."))
                {
                    LocalInstallation.SaveEnvironment(SelectedService, _environment.Text);
                    Write("Configuration enregistrée. Redémarrez le service. Conservez la même base et les réglages réseau communs dans les deux services.");
                }

                return Task.CompletedTask;
            })));
        environment.Add(_environment);
        page.Controls.Add(environment);

        var urls = new Card("Adresses d'écoute Web",
            "Indépendantes des variables ci-dessus. Adresses http:// ou https:// séparées par ;. Vérifier le certificat HTTPS et le pare-feu.");
        urls.Add(_urls);
        urls.Add(Theme.ButtonRow(
            Action("Lire les adresses", ButtonKind.Secondary, () =>
            {
                _urls.Text = LocalInstallation.ReadWebUrls();
                return Task.CompletedTask;
            }),
            Action("Enregistrer les adresses", ButtonKind.Primary, () =>
            {
                if (Confirm("Modifier les adresses d'écoute du Web ? Vérifiez le certificat HTTPS et le pare-feu."))
                {
                    LocalInstallation.SaveWebUrls(_urls.Text);
                    Write("Adresses enregistrées. Redémarrez le Web.");
                }

                return Task.CompletedTask;
            })));
        page.Controls.Add(urls);
        return page;
    }

    private TableLayoutPanel CreateLogsPage()
    {
        var page = Stack();
        var session = new Card("Journal de la session",
            "Actions effectuées depuis l'ouverture de cette fenêtre. Le journal Windows Application conserve tous les événements : "
            + "sources CertSight.Web, CertSight.Worker et CertSight Serveur.");
        session.Add(_output);
        session.Add(Theme.ButtonRow(Action("Ouvrir les journaux Windows", ButtonKind.Secondary, () =>
        {
            LocalInstallation.OpenEventViewer();
            return Task.CompletedTask;
        })));
        page.Controls.Add(session);
        return page;
    }

    private Panel CreateSidebar()
    {
        var sidebar = new Panel { Dock = DockStyle.Left, Width = 232, BackColor = Theme.Sidebar };
        var brand = new Panel { Dock = DockStyle.Top, Height = 76, BackColor = Theme.Sidebar };
        using (var logo = Theme.LoadIcon(new Size(32, 32)))
        {
            var image = logo?.ToBitmap();
            brand.Disposed += (_, _) => image?.Dispose();
            brand.Paint += (_, e) =>
            {
                var size = brand.LogicalToDeviceUnits(30);
                var left = brand.LogicalToDeviceUnits(20);
                var top = (brand.Height - size) / 2;
                if (image is not null)
                {
                    e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    e.Graphics.DrawImage(image, left, top, size, size);
                }

                var textLeft = left + size + brand.LogicalToDeviceUnits(10);
                var name = TextRenderer.MeasureText("CertSight", Theme.Brand);
                TextRenderer.DrawText(e.Graphics, "CertSight", Theme.Brand, new Point(textLeft, brand.Height / 2 - name.Height + 2), Color.White);
                TextRenderer.DrawText(e.Graphics, "Serveur", Theme.Small, new Point(textLeft + 1, brand.Height / 2 + 1), Theme.Teal);
            };
        }

        _navigation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _navigation.Controls.Add(new Label
        {
            Text = "ADMINISTRATION LOCALE",
            AutoSize = true,
            Font = Theme.Caption,
            ForeColor = Theme.SidebarMuted,
            Margin = new Padding(22, 8, 8, 6),
        }, 0, 0);

        var footer = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 64,
            Font = Theme.Small,
            ForeColor = Theme.SidebarMuted,
            Padding = new Padding(20, 0, 16, 12),
            TextAlign = ContentAlignment.BottomLeft,
            Text = $"Version {ServerStatusService.ApplicationVersion}\nFermer cette fenêtre n'arrête pas les services.",
        };
        sidebar.Controls.Add(footer);
        sidebar.Controls.Add(_navigation);
        sidebar.Controls.Add(brand);
        return sidebar;
    }

    private TableLayoutPanel CreateHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 2,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(28, 22, 28, 14),
            BackColor = Theme.Background,
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var titles = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Margin = new Padding(0),
        };
        titles.Controls.Add(_pageTitle);
        titles.Controls.Add(_pageSubtitle);
        header.Controls.Add(titles, 0, 0);

        var live = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0),
        };
        _live.Margin = new Padding(0, 7, 12, 0);
        _liveToggle.Margin = new Padding(0);
        live.Controls.Add(_live);
        live.Controls.Add(_liveToggle);
        header.Controls.Add(live, 1, 0);
        return header;
    }

    private Panel CreateStatusBar()
    {
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 30, BackColor = Theme.Surface };
        bar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0);
        };
        bar.Controls.Add(_feedback);
        return bar;
    }

    private void AddPage(string title, string subtitle, string glyph, Control page)
    {
        var button = new NavButton(title, glyph);
        var index = _pages.Count;
        button.Click += (_, _) => ShowPage(index);
        _navigation.Controls.Add(button, 0, index + 1);
        page.Visible = false;
        _host.Controls.Add(page);
        _pages.Add((button, page, title, subtitle));
    }

    private void ShowPage(int index)
    {
        _host.SuspendLayout();
        for (var i = 0; i < _pages.Count; i++)
        {
            _pages[i].Button.Selected = i == index;
            _pages[i].Page.Visible = i == index;
        }

        _host.AutoScrollPosition = Point.Empty;
        _host.ResumeLayout(performLayout: true);
        _pageTitle.Text = _pages[index].Title;
        _pageSubtitle.Text = _pages[index].Subtitle;
    }

    private async Task RefreshLiveAsync()
    {
        if (_refreshing || _paused || _closing.IsCancellationRequested || WindowState == FormWindowState.Minimized)
        {
            return;
        }

        _refreshing = true;
        try
        {
            var snapshot = await _monitor.CollectAsync(_closing.Token);
            if (!_closing.IsCancellationRequested && !_paused)
            {
                Apply(snapshot);
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
        }
        finally
        {
            _refreshing = false;
            if (_closing.IsCancellationRequested)
            {
                await _monitor.DisposeAsync();
            }
        }
    }

    private void Apply(ServerSnapshot snapshot)
    {
        ApplyService(snapshot.Web, _webTile, _webBadge, _webProcess);
        ApplyService(snapshot.Worker, _workerServiceTile, _workerServiceBadge, _workerProcess);
        _webCpu.Add(snapshot.Web.CpuPercent);
        _workerCpu.Add(snapshot.Worker.CpuPercent);
        _memory.Add(snapshot.Web.MemoryBytes is null && snapshot.Worker.MemoryBytes is null
            ? null
            : ((snapshot.Web.MemoryBytes ?? 0) + (snapshot.Worker.MemoryBytes ?? 0)) / 1_048_576.0);
        _latency.Add(snapshot.Overview?.Database.ResponseTime?.TotalMilliseconds);
        foreach (var chart in _charts)
        {
            chart.Redraw();
        }

        if (snapshot.Overview is { } overview)
        {
            ApplyOverview(overview);
        }
        else
        {
            var error = snapshot.Error ?? "Base de données indisponible.";
            _databaseTile.Set("Indisponible", error, Tone.Danger);
            _workerTile.Set("Inconnue", "Base de données requise", Tone.Neutral);
            _workerBadge.Set("État inconnu", Tone.Neutral);
            _networkBadge.Set("État inconnu", Tone.Neutral);
        }

        if (snapshot.AllowsPrivateAddresses is { } allows)
        {
            _networkBadge.Set(allows ? "Réseaux privés autorisés" : "Réseaux privés bloqués", allows ? Tone.Warning : Tone.Success);
        }

        var healthy = snapshot.Error is null && snapshot.Overview?.Database.Health != ModuleHealth.Error;
        var state = healthy ? "En direct" : snapshot.Overview is null ? "Données indisponibles" : "Base injoignable";
        _live.Set($"{state} · {snapshot.At:HH:mm:ss}", healthy ? Tone.Success : Tone.Warning);
        if (snapshot.Error != _lastError)
        {
            _lastError = snapshot.Error;
            Write(snapshot.Error is null ? "Statistiques en temps réel rétablies." : $"Statistiques indisponibles : {snapshot.Error}");
        }
    }

    private static void ApplyService(ServiceSample sample, StatTile tile, Badge badge, KeyValueList details)
    {
        var (label, tone) = sample.Status switch
        {
            null => ("Non installé", Tone.Danger),
            ServiceControllerStatus.Running => ("Démarré", Tone.Success),
            ServiceControllerStatus.Stopped => ("Arrêté", Tone.Danger),
            ServiceControllerStatus.StartPending => ("Démarrage…", Tone.Warning),
            ServiceControllerStatus.StopPending => ("Arrêt…", Tone.Warning),
            ServiceControllerStatus.Paused => ("Suspendu", Tone.Warning),
            _ => ("Transition…", Tone.Warning),
        };
        var cpu = sample.CpuPercent is { } percent ? Percent(percent) : "—";
        var memory = sample.MemoryBytes is { } bytes ? Bytes(bytes) : "—";
        tile.Set(label, sample.Status == ServiceControllerStatus.Running ? $"Processeur {cpu} · Mémoire {memory}" : "Service Windows", tone);
        badge.Set(label, tone);
        details.Set("Processeur", cpu);
        details.Set("Mémoire", memory);
    }

    private void ApplyOverview(ServerOverview overview)
    {
        var worker = overview.Worker;
        var (state, tone) = !worker.Running
            ? (worker.NeverStarted ? "Jamais démarré" : "Arrêté", Tone.Danger)
            : worker.Paused ? ("En pause", Tone.Warning)
            : worker.Busy ? ("Cycle en cours", Tone.Info)
            : ("Actif", Tone.Success);
        var seen = worker.LastSeenAt is { } lastSeen ? $"Signe de vie {Ago(lastSeen)}" : "Aucun signe de vie";
        _workerTile.Set(state, worker.RestartPending ? "Redémarrage demandé" : seen, tone);
        _workerBadge.Set(state, tone);

        var database = overview.Database;
        _databaseTile.Set(
            database.ResponseTime is { } latency ? $"{latency.TotalMilliseconds:0} ms" : "Erreur",
            database.Health switch
            {
                ModuleHealth.Ok => "PostgreSQL répond",
                ModuleHealth.Warning => "Temps de réponse élevé",
                _ => "PostgreSQL ne répond pas",
            },
            database.Health switch
            {
                ModuleHealth.Ok => Tone.Success,
                ModuleHealth.Warning => Tone.Warning,
                _ => Tone.Danger,
            });
        _pendingTile.Set($"{overview.PendingChecks:N0}", "Contrôles demandés, non traités", overview.PendingChecks > 0 ? Tone.Info : Tone.Success);
        _cycleTile.Set(
            worker.LastCycleAt is null ? "Aucun" : $"{worker.LastCycleChecks:N0} contrôle(s)",
            worker.LastCycleAt is { } cycle ? $"{Ago(cycle)} · {worker.LastCycleDuration.TotalSeconds:0.#} s" : "Aucun cycle enregistré",
            worker.LastError is null ? Tone.Neutral : Tone.Warning);
        _sizeTile.Set(Bytes(overview.DatabaseSizeBytes), "Base PostgreSQL CertSight", Tone.Neutral);
        _migrationsTile.Set($"{overview.PendingMigrations}",
            overview.PendingMigrations > 0 ? "Relancer l'installeur" : "Schéma à jour",
            overview.PendingMigrations > 0 ? Tone.Warning : Tone.Success);

        _workerDetails.Set("État", state, Theme.Of(tone));
        _workerDetails.Set("Hôte", worker.Host ?? "—");
        _workerDetails.Set("Version", worker.Version ?? "—");
        _workerDetails.Set("Démarré", Date(worker.StartedAt));
        _workerDetails.Set("Dernier signe de vie", worker.LastSeenAt is { } beat ? Ago(beat) : "—");
        _workerDetails.Set("Dernier cycle", worker.LastCycleAt is { } last
            ? $"{Date(last)} — {worker.LastCycleChecks} contrôle(s) en {worker.LastCycleDuration.TotalSeconds:0.#} s"
            : "—");
        _workerDetails.Set("Intervalle", worker.PollInterval > TimeSpan.Zero ? $"{worker.PollInterval.TotalSeconds:0} s" : "—");
        _workerDetails.Set("Dernière purge", worker.LastPruneAt is { } prune ? $"{Date(prune)} — {worker.LastPruneDeleted} ligne(s)" : "—");
        _workerDetails.Set("Dernière erreur", worker.LastError ?? "Aucune", worker.LastError is null ? null : Theme.Of(Tone.Danger));

        foreach (var count in overview.Counts)
        {
            _dataDetails.Set(count.Label, $"{count.Value:N0}");
        }

        _dataDetails.Set("Taille de la base", Bytes(overview.DatabaseSizeBytes));
    }

    private Sparkline Chart(string title, MetricHistory history, Func<double, string> format, double minimumScale, Tone tone)
    {
        var chart = new Sparkline(title, history, format, minimumScale, tone);
        _charts.Add(chart);
        return chart;
    }

    private string SelectedService => _service.SelectedItem as string
        ?? throw new InvalidOperationException("Sélectionnez un service.");

    private async Task ChangeServiceAsync(string name, bool running)
    {
        await Task.Run(() => LocalInstallation.SetRunning(name, running));
        Write($"{name} : {(running ? "démarré" : "arrêté")}.");
    }

    private Button WorkerAction(string text, ButtonKind kind, Func<WorkerControlService, Task> action) =>
        Action(text, kind, () => WithServicesAsync(async provider =>
        {
            LocalInstallation.Audit($"Worker : action locale « {text} » demandée.");
            await action(provider.GetRequiredService<WorkerControlService>());
            Write($"Worker : « {text} » transmis.");
        }));

    private Task SetPrivateAddressesAsync(bool enabled) => WithServicesAsync(async provider =>
    {
        LocalInstallation.Audit($"Politique réseau : accès privé {(enabled ? "autorisé" : "bloqué")} demandé.");
        await provider.GetRequiredService<ServerSettingsService>().SetAllowPrivateAddressesAsync(enabled, null, CancellationToken.None);
        Write("Politique réseau enregistrée et appliquée aux nouvelles connexions Web et Worker.");
    });

    private static async Task WithServicesAsync(Func<IServiceProvider, Task> action)
    {
        using var configuration = LocalInstallation.LoadConfiguration(
            Path.Combine(LocalInstallation.RootPath, "web"), LocalInstallation.ReadEnvironment(LocalInstallation.WebService));
        await using var services = LocalInstallation.CreateServices(configuration);
        await using var scope = services.CreateAsyncScope();
        await action(scope.ServiceProvider);
    }

    private static Task WithCertificateAsync(Action<LocalCertificateService> action, bool requireExisting) =>
        WithServicesAsync(provider =>
        {
            var options = provider.GetRequiredService<IOptions<LocalHttpsOptions>>().Value;
            if (!options.Enabled || !Path.IsPathFullyQualified(options.CertificatePath) || options.Password.Length < 12)
            {
                throw new InvalidOperationException("Configurez LocalHttps__Enabled, LocalHttps__CertificatePath (absolu) et LocalHttps__Password (12 caractères minimum) dans le service Web.");
            }

            if (requireExisting && !File.Exists(options.CertificatePath))
            {
                throw new InvalidOperationException("Aucun fichier PFX local. Arrêtez le Web, puis générez le certificat.");
            }

            action(provider.GetRequiredService<LocalCertificateService>());
            LocalInstallation.Audit("Opération sur le certificat HTTPS local terminée.");
            return Task.CompletedTask;
        });

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _host.Enabled = false;
        _navigation.Enabled = false;
        UseWaitCursor = true;
        _feedback.Text = "Opération en cours…";
        try
        {
            await action();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IOException
            or UnauthorizedAccessException or Win32Exception or CryptographicException or NpgsqlException or System.ServiceProcess.TimeoutException
            or OptionsValidationException or FormatException or System.Security.SecurityException)
        {
            // Do not copy connection strings or configuration values to logs (docs/security.md §4).
            Write($"Échec : {exception.GetType().Name}. Vérifiez les services, la base et la configuration.");
            MessageBox.Show(this, "Opération impossible. Vérifiez l'état des services, la configuration et les droits locaux.\n"
                + (exception is ArgumentException or InvalidOperationException ? exception.Message : exception.GetType().Name),
                "CertSight Serveur", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            UseWaitCursor = false;
            _navigation.Enabled = true;
            _host.Enabled = true;
            _busy = false;
        }

        await RefreshLiveAsync();
    }

    private void Write(string message)
    {
        _output.AppendText($"{DateTime.Now:T} — {message}{Environment.NewLine}");
        _feedback.Text = message.Split('\n')[0];
    }

    private bool Confirm(string message) =>
        MessageBox.Show(this, message, "CertSight Serveur", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private Button Action(string text, ButtonKind kind, Func<Task> action)
    {
        var button = Theme.Button(text, kind);
        button.Click += async (_, _) => await ExecuteAsync(action);
        return button;
    }

    private static TableLayoutPanel Stack()
    {
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            BackColor = Theme.Background,
            Margin = new Padding(0),
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        return stack;
    }

    /// <summary>Equal columns with a 12 px gutter between them, none on the outer edges.</summary>
    private static TableLayoutPanel Grid(int columns, params Control[] items)
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = columns,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
        };
        for (var i = 0; i < columns; i++)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        }

        for (var i = 0; i < items.Length; i++)
        {
            var item = items[i];
            item.Dock = DockStyle.Fill;
            item.Margin = new Padding(0, 0, i % columns == columns - 1 ? 0 : 12, item.Margin.Bottom);
            grid.Controls.Add(item);
        }

        return grid;
    }

    private static TableLayoutPanel Field(string label, Control input)
    {
        var field = new TableLayoutPanel
        {
            ColumnCount = 1,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 4),
        };
        field.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        field.Controls.Add(new Label { Text = label, AutoSize = true, Font = Theme.Strong, ForeColor = Theme.Text, Margin = new Padding(0, 0, 0, 4) });
        field.Controls.Add(input);
        return field;
    }

    private static TextBox Input(string text = "") => new()
    {
        Text = text,
        Dock = DockStyle.Fill,
        Font = Theme.Body,
        BorderStyle = BorderStyle.FixedSingle,
        Margin = new Padding(0, 0, 0, 8),
    };

    private static TextBox Editor(bool readOnly, int height) => new()
    {
        Multiline = true,
        ReadOnly = readOnly,
        ScrollBars = ScrollBars.Both,
        WordWrap = false,
        Dock = DockStyle.Fill,
        Height = height,
        Font = Theme.Mono,
        BorderStyle = BorderStyle.FixedSingle,
        BackColor = readOnly ? Color.FromArgb(0xf8, 0xfa, 0xfc) : Theme.Surface,
        ForeColor = Theme.Text,
        Margin = new Padding(0, 4, 0, 8),
    };

    private static string Percent(double value) => $"{value:0.0} %";

    private static string Bytes(long bytes) => bytes >= 1L << 30
        ? $"{bytes / (double)(1L << 30):0.0} Go"
        : $"{bytes / 1_048_576.0:0} Mo";

    private static string Date(DateTimeOffset? value) => value is { } date ? date.LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss", CultureInfo.CurrentCulture) : "—";

    private static string Ago(DateTimeOffset value)
    {
        var elapsed = DateTimeOffset.Now - value;
        return elapsed switch
        {
            { TotalSeconds: < 1 } => "à l'instant",
            { TotalMinutes: < 1 } => $"il y a {elapsed.TotalSeconds:0} s",
            { TotalHours: < 1 } => $"il y a {elapsed.TotalMinutes:0} min",
            { TotalDays: < 1 } => $"il y a {elapsed.TotalHours:0} h",
            _ => $"le {value.LocalDateTime:dd.MM.yyyy HH:mm}",
        };
    }
}
