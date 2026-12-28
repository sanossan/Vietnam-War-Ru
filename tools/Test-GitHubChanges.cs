using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

internal static class TestGitHubChanges
{
    static void Main()
    {
        var entries = new SortedDictionary<Version, string>();
        entries[new Version("0.10.0")] = "fallback";
        var first = new List<object>();
        const string body = "## Что нового\r\n\r\n- **Пункт** `1`\r\n## Установка\r\nЛишнее";
        first.Add(new { tag_name = "v0.9.9", body });
        first.Add(new { tag_name = "v0.9.8", body, draft = true });
        first.Add(new { tag_name = "v0.9.7", body, prerelease = true });
        first.Add(new { tag_name = "v0.9.6", body });
        first.Add(new { tag_name = "v0.11.0", body });
        first.Add(new { tag_name = "v0.10.0", body = "## Установка" });
        while (first.Count < 100) first.Add(new { tag_name = "invalid", body });
        var json = new JavaScriptSerializer();
        GitHubChanges.Merge(entries, new Version("0.9.6"), new Version("0.10.0"),
            page => json.Serialize(page == 1 ? first :
                new List<object> { new { tag_name = "v0.9.10", body } }));
        if (entries.Count != 3 || entries[new Version("0.10.0")] != "fallback" ||
            entries[new Version("0.9.9")] != "• Пункт 1" ||
            entries[new Version("0.9.10")] != "• Пункт 1") throw new Exception("GitHub changes");
    }
}
