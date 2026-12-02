// ============================================================
// [파일 역할] AI별 문서 대화의 로컬 보관 — 인증 정보와 분리
// [핵심 메서드] Load / Save — 문서·AI별 최근 대화 저장
// [연결 문서] docs/FLOW.md #AI-모델-선택
// [최종 동기화] 2026-12-01
// ============================================================
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace BimOnPanel.Shell;
public sealed record AccountMessage(string Role, string Text);
public static class AccountConversation
{
    public static List<AccountMessage> Load(string directory, string key, string provider)
    {
        string path = FilePath(directory, key, provider);
        return File.Exists(path) ? JsonSerializer.Deserialize<List<AccountMessage>>(File.ReadAllText(path)) ?? [] : [];
    }
    public static void Save(string directory, string key, string provider, List<AccountMessage> messages)
    {
        string path = FilePath(directory, key, provider);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(messages)); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private static string FilePath(string directory, string key, string provider) => Path.Combine(directory,
        "conversations", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(provider + ":" + key))) + ".json");
}
