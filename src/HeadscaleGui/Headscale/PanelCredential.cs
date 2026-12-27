using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace HeadscaleGui.Headscale;

public sealed class PanelCredential
{
    private readonly string? keyFile;
    private readonly string? vaultProfile;
    private readonly string? vaultScript;
    private volatile string? value;

    public PanelCredential(IConfiguration settings, IWebHostEnvironment environment)
    {
        keyFile = settings["Headscale:Api_Key_File"];
        if (settings.GetValue("Headscale:InfisicalRotation", false) &&
            Environment.GetEnvironmentVariable("CREDENTIALS_DIRECTORY") is { Length: > 0 } credentialsDirectory)
        {
            vaultProfile = Path.Combine(credentialsDirectory, "infisical.json");
            vaultScript = Path.Combine(environment.ContentRootPath, "deploy", "infisical.py");
        }

        value = (keyFile is { Length: > 0 } ? File.ReadAllText(keyFile) : settings["Headscale:Api_Key"])?.Trim();
    }

    internal string? Value => value;
    internal SemaphoreSlim RotationLock { get; } = new(1);
    public bool CanPersist => keyFile is { Length: > 0 } || vaultProfile is not null;
    public string StoreName => vaultProfile is not null ? "Infisical"
        : keyFile is { Length: > 0 } ? "Arquivo local protegido" : "Configuração do backend";

    internal void Activate(string replacement) => value = replacement;

    internal async Task<CredentialWrite> Persist(string expected, string replacement)
    {
        if (vaultProfile is not null)
            return await PersistInVault(expected, replacement);
        if (keyFile is not { Length: > 0 })
            return CredentialWrite.Rejected;

        var destination = Path.GetFullPath(keyFile);
        var staging = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if ((await File.ReadAllTextAsync(destination)).Trim() != expected)
                return CredentialWrite.Rejected;

            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

            await using (var output = new FileStream(staging, options))
            {
                await output.WriteAsync(Encoding.UTF8.GetBytes(replacement + "\n"));
                output.Flush(flushToDisk: true);
            }

            File.Move(staging, destination, overwrite: true);
            return CredentialWrite.Confirmed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CredentialWrite.Rejected;
        }
        finally
        {
            try { File.Delete(staging); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private async Task<CredentialWrite> PersistInVault(string expected, string replacement)
    {
        var start = new ProcessStartInfo("/usr/bin/python3")
        {
            UseShellExecute = false,
            RedirectStandardInput = true
        };
        start.ArgumentList.Add(vaultScript!);
        start.ArgumentList.Add("replace");
        start.ArgumentList.Add(vaultProfile!);
        // The helper receives the two keys solely on stdin.
        start.Environment.Remove("HEADSCALE__API_KEY");
        using var process = new Process { StartInfo = start };
        try
        {
            if (!process.Start())
                return CredentialWrite.Rejected;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return CredentialWrite.Rejected;
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(70));
        try
        {
            await process.StandardInput.WriteAsync(JsonSerializer.Serialize(new[] { expected, replacement }).AsMemory(), timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
            return process.ExitCode switch
            {
                0 => CredentialWrite.Confirmed,
                2 => CredentialWrite.Rejected,
                _ => CredentialWrite.Unconfirmed
            };
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException)
        {
            if (!process.HasExited)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { }
            }
            return CredentialWrite.Unconfirmed;
        }
    }
}

internal enum CredentialWrite { Confirmed, Rejected, Unconfirmed }
