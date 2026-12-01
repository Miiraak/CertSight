using System.Security.Principal;

namespace CertSight.Server;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
        {
            MessageBox.Show("Cette application exige les droits d'administration Windows.", "CertSight Serveur",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        using var instance = new Mutex(initiallyOwned: true, @"Global\CertSight.Server.Console", out var created);
        if (!created)
        {
            MessageBox.Show("L'application CertSight Serveur est déjà ouverte.", "CertSight Serveur",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.Run(new ServerForm());
    }
}
