using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace ControlTime;

// The dashboard downloads only its own edition over HTTPS. Installation stays interactive.
internal sealed class AppUpdates
{
    private const string BaseUrl = "https://raw.githubusercontent.com/moonbliiss/ControlTime/downloads/";
#if NETFRAMEWORK
    private const string Filename = "ControlTime-Setup-Win7.exe";
#else
    private const string Filename = "ControlTime-Setup-x64.exe";
#endif
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromMinutes(3), MaxResponseContentBufferSize = 96 * 1024 * 1024
    };
    public static readonly Version Current = Assembly.GetExecutingAssembly().GetName().Version!;
    private readonly Stopwatch sinceCheck = new();
    private string? installer;
    private string? digest;
    private bool checking;
    public string Message { get; private set; } = $"ControlTime {Current.ToString(3)}";
    public bool CanInstall => installer != null;
    public bool Checking => checking;
    public bool Due => !checking && !CanInstall && (!sinceCheck.IsRunning || sinceCheck.Elapsed.TotalHours >= 24);

    public async Task Check()
    {
        if (checking || CanInstall) return;
        checking = true;
        sinceCheck.Restart();
        Message = "Проверка обновлений…";
        try
        {
            using var manifest = JsonDocument.Parse(await Http.GetStringAsync(BaseUrl + "update.json"));
            var root = manifest.RootElement;
            var version = Version.Parse(root.GetProperty("version").GetString()!);
            if (version <= Current)
            {
                Message = $"Установлена последняя версия {Current.ToString(3)}";
                return;
            }
            string expected = root.GetProperty(Filename).GetString()!;
            if (expected.Length != 64 || !expected.All(Uri.IsHexDigit)) throw new InvalidDataException();
            Message = $"Загрузка версии {version}…";
            byte[] data = await Http.GetByteArrayAsync(BaseUrl + Filename);
            string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ControlTime", "Updates", version.ToString());
            string path = Path.Combine(directory, Filename);
            await Task.Run(() =>
            {
                using var buffer = new MemoryStream(data);
                Verify(buffer, expected);
                Directory.CreateDirectory(directory);
                File.WriteAllBytes(path, data);
            });
            digest = expected;
            installer = path;
            Message = $"Готова версия {version} · сохраните изменения";
        }
        catch (InvalidDataException)
        {
            Message = "Сумма SHA-256 не совпала. Установка отменена.";
        }
        catch (Exception)
        {
            Message = "Не удалось обновить. Проверьте сеть и дату Windows.";
        }
        finally { checking = false; }
    }

    private static void Verify(Stream stream, string expected)
    {
        using var sha = SHA256.Create();
        string actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }

    public void Install()
    {
        if (installer == null || digest == null) return;
        try
        {
            using var file = new FileStream(installer, FileMode.Open, FileAccess.Read, FileShare.Read);
            Verify(file, digest);
            using var process = Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true, Verb = "runas" });
        }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode == 1223)
        {
            Message = "Установка отменена. Можно повторить позже.";
        }
        catch (Exception)
        {
            installer = null;
            Message = "Не удалось запустить установщик. Проверьте заново.";
        }
    }
}
