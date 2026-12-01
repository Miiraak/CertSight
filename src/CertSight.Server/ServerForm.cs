using System.ComponentModel;
using System.Security.Cryptography;
using System.ServiceProcess;
using CertSight.Infrastructure.Identity;
using CertSight.Infrastructure.Monitoring;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CertSight.Server;

internal sealed class ServerForm : Form
{
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill };
    private readonly Label _status = new() { AutoSize = true };
    private readonly Label _feedback = new() { AutoSize = true, Dock = DockStyle.Bottom, Text = "Prêt." };
    private readonly TextBox _output = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill };
    private readonly ComboBox _service = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _environment = new() { Multiline = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, WordWrap = false };
    private readonly TextBox _hosts = new() { Text = "localhost", Width = 450 };
    private readonly NumericUpDown _days = new() { Minimum = 1, Maximum = 397, Value = 365 };
    private string? _loadedService;
    private bool _busy;

    public ServerForm()
    {
        Text = "CertSight Serveur — Administration locale";
        MinimumSize = new Size(850, 600);
        Size = new Size(1050, 750);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Controls.Add(_tabs);
        Controls.Add(_feedback);
        CreateServicesTab();
        CreateWorkerTab();
        CreateNetworkTab();
        CreateCertificateTab();
        CreateConfigurationTab();
        var logs = AddTab("Journaux");
        var actions = Actions();
        AddButton(actions, "Ouvrir les journaux Windows", () =>
        {
            LocalInstallation.OpenEventViewer();
            return Task.CompletedTask;
        });
        actions.Controls.Add(Note("Journal Application : sources CertSight.Web, CertSight.Worker et CertSight Serveur."));
        logs.Controls.Add(_output);
        logs.Controls.Add(actions);
        Shown += async (_, _) => await ExecuteAsync(RefreshStatusAsync);
        FormClosing += (_, e) => e.Cancel = _busy;
    }

    private void CreateServicesTab()
    {
        var page = AddTab("Services");
        var actions = Actions();
        actions.Controls.Add(Note("Les services continuent de fonctionner après la fermeture de cette application."));
        actions.Controls.Add(_status);
        AddButton(actions, "Actualiser l'état", RefreshStatusAsync);
        AddButton(actions, "Démarrer le serveur", async () =>
        {
            await ChangeServiceAsync(LocalInstallation.WebService, true);
            await ChangeServiceAsync(LocalInstallation.WorkerService, true);
        });
        AddButton(actions, "Arrêter le serveur", async () =>
        {
            if (!Confirm("Arrêter le Web et le Worker pour tous les utilisateurs ?"))
            {
                return;
            }

            await ChangeServiceAsync(LocalInstallation.WorkerService, false);
            await ChangeServiceAsync(LocalInstallation.WebService, false);
        });
        foreach (var name in new[] { LocalInstallation.WebService, LocalInstallation.WorkerService })
        {
            var row = Actions();
            row.Controls.Add(Note(name));
            AddButton(row, "Démarrer", () => ChangeServiceAsync(name, true));
            AddButton(row, "Arrêter", async () =>
            {
                if (Confirm($"Arrêter {name} pour tous les utilisateurs ?"))
                {
                    await ChangeServiceAsync(name, false);
                }
            });
            AddButton(row, "Redémarrer", async () =>
            {
                if (Confirm($"Redémarrer {name} ? Les opérations en cours seront interrompues."))
                {
                    await ChangeServiceAsync(name, false);
                    await ChangeServiceAsync(name, true);
                }
            });
            actions.Controls.Add(row);
        }

        page.Controls.Add(actions);
    }

    private void CreateWorkerTab()
    {
        var actions = Actions();
        actions.Controls.Add(Note("Ordres partagés par tous les MSP, transmis par PostgreSQL. Le Worker doit être démarré."));
        AddButton(actions, "État détaillé", () => WithServicesAsync(async provider =>
        {
            var overview = await provider.GetRequiredService<ServerStatusService>().GetOverviewAsync(CancellationToken.None);
            var worker = overview.Worker;
            Write($"Worker : {(worker.Running ? "actif" : "arrêté")}, pause : {worker.Paused}, hôte : {worker.Host}, version : {worker.Version}");
            Write($"Dernier cycle : {worker.LastCycleAt}, {worker.LastCycleChecks} contrôles en {worker.LastCycleDuration}. Dernière erreur : {worker.LastError ?? "aucune"}");
            Write($"Dernière purge : {worker.LastPruneAt}, {worker.LastPruneDeleted} lignes. Base : {overview.DatabaseSizeBytes / 1_048_576} Mo, migrations en attente : {overview.PendingMigrations}.");
            foreach (var count in overview.Counts)
            {
                Write($"{count.Label} : {count.Value}");
            }
        }));
        AddWorkerButton(actions, "Lancer un cycle", control => control.RequestCycleAsync(null, CancellationToken.None));
        AddWorkerButton(actions, "Mettre en pause", control => control.PauseAsync(null, CancellationToken.None));
        AddWorkerButton(actions, "Reprendre", control => control.ResumeAsync(null, CancellationToken.None));
        AddWorkerButton(actions, "Purger l'historique", async control =>
        {
            if (Confirm("Appliquer immédiatement la rétention de tous les comptes MSP ? Cette suppression est irréversible."))
            {
                await control.RequestPruneAsync(null, CancellationToken.None);
            }
        });
        AddTab("Worker").Controls.Add(actions);
    }

    private void CreateNetworkTab()
    {
        var actions = Actions();
        actions.Controls.Add(Note("La garde anti-SSRF reste active. L'accès privé expose les réseaux internes à tous les comptes MSP."));
        AddButton(actions, "Lire la politique réseau", () => WithServicesAsync(async provider =>
        {
            var enabled = await provider.GetRequiredService<ServerNetworkPolicy>().AllowsPrivateAddressesAsync(CancellationToken.None);
            Write($"Accès aux réseaux privés : {(enabled ? "autorisé" : "bloqué")}.");
        }));
        AddButton(actions, "Autoriser les réseaux privés", async () =>
        {
            if (Confirm("Je comprends que tous les MSP pourront joindre les adresses privées et réservées. Autoriser cet accès ?"))
            {
                await SetPrivateAddressesAsync(true);
            }
        });
        AddButton(actions, "Bloquer les réseaux privés", () => SetPrivateAddressesAsync(false));
        AddTab("Réseau").Controls.Add(actions);
    }

    private void CreateCertificateTab()
    {
        var actions = Actions();
        actions.Controls.Add(Note("Certificat auto-signé LocalHttps uniquement. Arrêter le Web avant tout renouvellement, puis le redémarrer. Les certificats Kestrel/proxy restent gérés au déploiement."));
        actions.Controls.Add(Note("Noms DNS / IP, séparés par des virgules :"));
        actions.Controls.Add(_hosts);
        actions.Controls.Add(Note("Validité en jours :"));
        actions.Controls.Add(_days);
        AddButton(actions, "Consulter le certificat", () => WithCertificateAsync(certificate =>
        {
            var status = certificate.GetStatus() ?? throw new InvalidOperationException("Aucun certificat local.");
            _hosts.Text = string.Join(", ", status.Hosts);
            Write($"HTTPS : {status.Subject}, du {status.NotBefore:g} au {status.NotAfter:g}. SAN : {string.Join(", ", status.Hosts)}. SHA-256 : {status.Thumbprint}");
        }, requireExisting: true));
        AddButton(actions, "Générer / renouveler", async () =>
        {
            if (Confirm("Remplacer le certificat local ? Vous devrez réimporter le certificat public sur les postes de confiance."))
            {
                LocalInstallation.RequireStopped(LocalInstallation.WebService);
                var hosts = _hosts.Text;
                var days = (int)_days.Value;
                await WithCertificateAsync(certificate => certificate.Generate(hosts, days, null), requireExisting: false);
                Write("Certificat enregistré. Redémarrez le Web et actualisez les postes de confiance.");
            }
        });
        AddButton(actions, "Exporter le certificat public", async () =>
        {
            using var dialog = new SaveFileDialog { Filter = "Certificat public (*.cer)|*.cer", FileName = "certsight-local.cer" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                await WithCertificateAsync(certificate => File.WriteAllBytes(dialog.FileName, certificate.ExportPublicCertificate()), requireExisting: true);
                Write("Certificat public exporté, sans clé privée.");
            }
        });
        AddTab("HTTPS").Controls.Add(actions);
    }

    private void CreateConfigurationTab()
    {
        var page = AddTab("Configuration");
        var actions = Actions();
        actions.Controls.Add(Note("Configuration technique du service Windows (prioritaire sur appsettings.json). Secrets visibles : usage local administrateur uniquement. Arrêter le service avant d'enregistrer, puis le redémarrer. Référence : docs/deployment.md §8."));
        _service.Items.AddRange([LocalInstallation.WebService, LocalInstallation.WorkerService]);
        _service.SelectedIndex = 0;
        _service.SelectedIndexChanged += (_, _) =>
        {
            _environment.Clear();
            _loadedService = null;
        };
        actions.Controls.Add(_service);
        AddButton(actions, "Charger", () =>
        {
            _environment.Lines = LocalInstallation.ReadEnvironment(SelectedService);
            _loadedService = SelectedService;
            return Task.CompletedTask;
        });
        AddButton(actions, "Enregistrer", () =>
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
        });
        var urls = new TextBox { Width = 600 };
        actions.Controls.Add(Note("Adresses d'écoute Web (indépendantes des variables ci-dessous) :"));
        actions.Controls.Add(urls);
        AddButton(actions, "Lire les adresses", () =>
        {
            urls.Text = LocalInstallation.ReadWebUrls();
            return Task.CompletedTask;
        });
        AddButton(actions, "Enregistrer les adresses", () =>
        {
            if (Confirm("Modifier les adresses d'écoute du Web ? Vérifiez le certificat HTTPS et le pare-feu."))
            {
                LocalInstallation.SaveWebUrls(urls.Text);
                Write("Adresses enregistrées. Redémarrez le Web.");
            }

            return Task.CompletedTask;
        });
        page.Controls.Add(_environment);
        page.Controls.Add(actions);
    }

    private string SelectedService => _service.SelectedItem as string
        ?? throw new InvalidOperationException("Sélectionnez un service.");

    private async Task ChangeServiceAsync(string name, bool running)
    {
        await Task.Run(() => LocalInstallation.SetRunning(name, running));
        await RefreshStatusAsync();
    }

    private Task RefreshStatusAsync()
    {
        _status.Text = $"Web : {StatusLabel(LocalInstallation.GetStatus(LocalInstallation.WebService))} — Worker : {StatusLabel(LocalInstallation.GetStatus(LocalInstallation.WorkerService))}";
        return Task.CompletedTask;
    }

    private void AddWorkerButton(Control parent, string text, Func<WorkerControlService, Task> action) =>
        AddButton(parent, text, () => WithServicesAsync(async provider =>
        {
            LocalInstallation.Audit($"Worker : action locale « {text} » demandée.");
            await action(provider.GetRequiredService<WorkerControlService>());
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
        _tabs.Enabled = false;
        UseWaitCursor = true;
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
            _tabs.Enabled = true;
            _busy = false;
        }
    }

    private void Write(string message)
    {
        _output.AppendText($"{DateTime.Now:T} — {message}{Environment.NewLine}");
        _feedback.Text = message.Split('\n')[0];
    }

    private bool Confirm(string message) =>
        MessageBox.Show(this, message, "CertSight Serveur", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;

    private TabPage AddTab(string title)
    {
        var page = new TabPage(title) { Padding = new Padding(12), AutoScroll = true };
        _tabs.TabPages.Add(page);
        return page;
    }

    private void AddButton(Control parent, string text, Func<Task> action)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(8) };
        button.Click += async (_, _) => await ExecuteAsync(action);
        parent.Controls.Add(button);
    }

    private static FlowLayoutPanel Actions() => new()
    {
        Dock = DockStyle.Top,
        AutoSize = true,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        Padding = new Padding(4),
    };

    private static Label Note(string text) => new() { Text = text, AutoSize = true, MaximumSize = new Size(780, 0), Margin = new Padding(4, 8, 4, 8) };

    private static string StatusLabel(ServiceControllerStatus status) => status switch
    {
        ServiceControllerStatus.Running => "Démarré",
        ServiceControllerStatus.Stopped => "Arrêté",
        ServiceControllerStatus.StartPending => "Démarrage en cours",
        ServiceControllerStatus.StopPending => "Arrêt en cours",
        ServiceControllerStatus.Paused => "Suspendu",
        _ => "Transition en cours",
    };
}
