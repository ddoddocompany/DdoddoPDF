using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DdoddoPDF.Core.Ai;

/// <summary>
/// Gemini API 키, Pro 라이선스 키, 기기 ID 를 윈도우 DPAPI(현재 사용자)로 암호화해
/// <c>%LOCALAPPDATA%\DdoddoPDF\secrets.dat</c> 에 둔다. 다른 사용자나 다른 PC 에서는 풀리지 않는다.
/// 값은 어디에도 기록하지 않는다.
/// </summary>
#pragma warning disable CA1416 // 이 프로그램은 윈도우 전용이다.
public sealed class SecureKeyStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("DdoddoPDF.secrets.v1");

    private readonly string _file;

    public SecureKeyStore()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DdoddoPDF", "secrets.dat"))
    {
    }

    public SecureKeyStore(string file)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        _file = Path.GetFullPath(file);
    }

    // record 로 두지 않는다. ToString 에 값이 찍히면 안 된다.
    private sealed class Secrets
    {
        public string? GeminiKey { get; set; }
        public string? LicenseKey { get; set; }
        public string? DeviceId { get; set; }
    }

    public string? GetGeminiKey() => ReadOrEmpty().GeminiKey;
    public string? GetLicenseKey() => ReadOrEmpty().LicenseKey;
    public bool HasGeminiKey => !string.IsNullOrEmpty(GetGeminiKey());
    public bool HasLicenseKey => !string.IsNullOrEmpty(GetLicenseKey());

    /// <summary>null 이나 빈 값이면 지운다.</summary>
    public void SetGeminiKey(string? value) => Update(s => s.GeminiKey = Clean(value));

    public void SetLicenseKey(string? value) => Update(s => s.LicenseKey = Clean(value));

    /// <summary>저장 파일을 통째로 지운다(기기 ID 포함).</summary>
    public void Clear()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    /// <summary>이 PC 를 구별하는 임의의 값. 처음 한 번 만들어 저장한다. 하드웨어 정보는 담지 않는다.</summary>
    public string GetOrCreateDeviceId()
    {
        if (ReadOrEmpty().DeviceId is { Length: > 0 } id) return id;
        string created = Guid.NewGuid().ToString("N");
        Update(s => s.DeviceId = created);
        return created;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private Secrets ReadOrEmpty()
    {
        try { return Read(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new Secrets(); }
    }

    // 파일을 못 여는 것(IOException)은 그대로 던진다. 빈 값으로 덮어쓰면 저장된 키가 사라진다.
    private Secrets Read()
    {
        if (!File.Exists(_file)) return new Secrets();
        byte[] encrypted = File.ReadAllBytes(_file);
        byte[]? plain = null;
        try
        {
            plain = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Secrets>(plain) ?? new Secrets();
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return new Secrets();   // 다른 PC 에서 복사했거나 깨진 파일. 다시 넣으면 새로 쓴다
        }
        finally
        {
            if (plain != null) CryptographicOperations.ZeroMemory(plain);
        }
    }

    private void Update(Action<Secrets> change)
    {
        var secrets = Read();
        change(secrets);
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(secrets);
        string temp = _file + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllBytes(temp, ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser));
            File.Move(temp, _file, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
#pragma warning restore CA1416
