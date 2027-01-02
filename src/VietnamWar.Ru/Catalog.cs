using System.Text.RegularExpressions;

namespace VietnamWar.Ru;

internal sealed class Catalog
{
    internal const string CharacterSummary = "GeneralInfo/MainText";
    internal const string CharacterSkills = "CharacterInfoUI/Skills";
    internal const string CharacterEquipment = "CharacterInfoUI/Equipment";
    internal const string WeaponSlot = "WeaponButtons/NameText";
    internal const string CharacterSpecialItem = "CharacterInfoUI/SpecialItem";
    internal const string BuildInfo = "BuildHintInformation";

    private readonly Dictionary<(string Scene, string Object, string Text), string> lines = new();
    private readonly List<(Regex Pattern, string Translation, bool HasTarget)> templates = new();
    private readonly List<(string Source, string Translation)> missionParts = new();
    private readonly Dictionary<string, string> statLabels = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Scene, string Object, string Source), string?> recent = new();

    public int TextCount => lines.Count;

    public Catalog(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "text*.tsv").OrderBy(path => path, StringComparer.Ordinal))
        {
            foreach (var row in Rows(file))
            {
                if (row.Length != 2 && row.Length != 4)
                    throw new FormatException($"{file}: expected 2 or 4 columns");

                var key = row.Length == 2 ? ("", "", Normalize(row[0])) : (row[0], row[1], Normalize(row[2]));
                var translation = row[^1];
                if (key.Item3.Length == 0 || translation.Length == 0)
                    throw new FormatException($"{file}: empty source or translation");
                if (lines.TryGetValue(key, out var previous) && previous != translation)
                    throw new FormatException($"{file}: conflicting translations for {key}");
                lines[key] = translation;
                if (Path.GetFileName(file) == "text-mission-parts.tsv")
                    missionParts.Add((key.Item3, translation));
            }
        }

        foreach (var row in Rows(Path.Combine(directory, "templates.tsv")))
        {
            if (row.Length != 2 || !row[0].StartsWith('^') || !row[0].EndsWith('$'))
                throw new FormatException("templates.tsv: expected an anchored regex and its translation");
            var pattern = new Regex(row[0], RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));
            // Regex comments are understood by both .NET and tools/Coverage.py.
            bool hasTarget = row[0].StartsWith("^(?#target)", StringComparison.Ordinal);
            if (hasTarget && (!pattern.GetGroupNumbers().Contains(1) || !row[1].Contains("$1")))
                throw new FormatException($"templates.tsv: expected a target in group 1 in {row[0]}");
            templates.Add((pattern, row[1], hasTarget));
        }

        foreach (var row in Rows(Path.Combine(directory, "statistics.tsv")))
        {
            if (row.Length != 2 || row.Any(string.IsNullOrWhiteSpace))
                throw new FormatException("statistics.tsv: expected two field names");
            statLabels.Add(row[0], row[1]);
        }
    }

    public string? Translate(string scene, string objectName, string source)
    {
        // HUD values can be assigned every frame, including values without a translation.
        if (source.Length > 1024)
            return FindTranslation(scene, objectName, source);

        var key = (scene, objectName, source);
        if (recent.TryGetValue(key, out var translation))
            return translation;

        translation = FindTranslation(scene, objectName, source);
        if (recent.Count >= 4096)
            recent.Clear();
        recent[key] = translation;
        return translation;
    }

    private string? FindTranslation(string scene, string objectName, string source)
    {
        // BuildInfo joins the statistics and hint with one space. The VC water
        // tower has neither. An empty string, in contrast, closes the panel.
        if (objectName == BuildInfo && source == " ")
            return lines.GetValueOrDefault(("", BuildInfo, "No info."));

        var text = Normalize(source);
        if (text.Length == 0)
            return null;

        if (objectName == CharacterEquipment && TranslateEquipmentCaption(text) is { } caption)
            return caption;

        if (lines.TryGetValue((scene, objectName, text), out var translation)
            || lines.TryGetValue((scene, "", text), out translation)
            || lines.TryGetValue(("", objectName, text), out translation)
            || lines.TryGetValue(("", "", text), out translation))
            return translation;

        if (objectName == "MissionText" && TranslateMission(text) is { } mission)
            return mission;

        if (objectName == "HeaderPlaceTimeText" && TranslateMissionHeader(text) is { } header)
            return header;

        // IntelManager appends the four-digit year directly to the base name.
        if (objectName == "HeaderDateText" && IntelHeader.Match(text) is { Success: true } report)
            return MissionTarget(report.Groups[1].Value.TrimEnd()) + ", " + report.Groups[2].Value + " г.";

        if (objectName == "BaseName" && lines.TryGetValue(("", CharacterSummary, text), out var baseName))
            return baseName;

        if (objectName == "MapIconMissionDIst")
        {
            var distance = MissionDistance.Match(text);
            if (distance.Success && lines.TryGetValue(("", objectName, distance.Groups[2].Value), out var unit))
                return distance.Groups[1].Value + " " + unit;
        }

        if (objectName is "WeaponToPickupText" or "WeaponToDropText" &&
            TranslateWeaponSupply(text) is { } weaponSupply)
            return weaponSupply;

        if (objectName == BuildInfo && TranslateBuildInfo(text) is { } buildInfo)
            return buildInfo;

        const string requiredRank = "Req. Rank ";
        if (objectName == "RequiredRankText" && text.StartsWith(requiredRank, StringComparison.Ordinal) &&
            lines.TryGetValue(("", objectName, requiredRank.TrimEnd()), out var rankCaption))
        {
            string rank = text[requiredRank.Length..];
            return string.Format(rankCaption, lines.GetValueOrDefault(("", "CommanderNameText", rank), rank));
        }

        const string tipPrefix = "Tip: ";
        if (text.StartsWith(tipPrefix, StringComparison.Ordinal) &&
            lines.TryGetValue(("", "", text[tipPrefix.Length..]), out translation))
            return "Совет: " + translation;

        if (objectName == "CommanderNameText")
        {
            // The game combines the army rank and the generated name in one label.
            for (int end = text.LastIndexOf(' '); end > 0; end = text.LastIndexOf(' ', end - 1))
            {
                if (lines.TryGetValue(("", objectName, text[..end]), out var rank))
                    return rank + text[end..];
            }
        }

        foreach (var (pattern, translated, hasTarget) in templates)
        {
            var match = pattern.Match(text);
            if (!match.Success)
                continue;
            if (hasTarget)
            {
                var name = MissionTarget(match.Groups[1].Value.Trim());
                if (match.Groups.Count == 2)
                    return translated.Replace("$1", name);
                // Preserve literal dollar signs in names while expanding the other captures.
                return match.Result(translated.Replace("$1", name.Replace("$", "$$")));
            }
            return match.Result(translated);
        }
        // SkillsUI appends a plus to the weapon name from the equipment
        // catalogue. Prefer explicit skill messages and mastery templates.
        if (objectName is "SkillGainLine1" or "SkillGainLine2" or "SkillGainLine3" or "SkillGainLine4" &&
            text.EndsWith('+'))
        {
            var item = text[..^1].TrimEnd();
            if (TryEquipmentName(item, out var weapon) || lines.TryGetValue(("", WeaponSlot, item), out weapon))
                return weapon + "+";
        }
        if (objectName is "InventoryMainText" or CharacterSummary or CharacterSkills ||
            (scene == "StartMenu" && objectName is "CommonStatsNam" or "USStatsNam" or "VCStatsNam"))
            return TranslateFields(source, objectName);
        return null;
    }

    private static readonly Regex MissionHeader = new(@"^(?:(.+), )?(\d{1,2})\.(\d{1,2})\.(\d{4}) (\d{2}:\d{2})$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));
    private static readonly Regex IntelHeader = new(@"^(.+)(\d{4})\.$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));
    private static readonly Regex MissionDistance = new(@"^(\d+)(km|m)$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));

    private string MissionTarget(string name) =>
        lines.GetValueOrDefault(("", "", name)) ?? lines.GetValueOrDefault(("", CharacterSummary, name), name);

    private string? TranslateMissionHeader(string text)
    {
        // The game writes month.day.year. The comma before the time keeps a
        // localized label from being converted again when the panel reopens.
        var date = MissionHeader.Match(text);
        if (!date.Success)
            return lines.GetValueOrDefault(("", CharacterSummary, text));
        var fields = date.Groups;
        string prefix = fields[1].Success ? MissionTarget(fields[1].Value.Trim()) + ", " : "";
        return $"{prefix}{fields[3].Value.PadLeft(2, '0')}.{fields[2].Value.PadLeft(2, '0')}.{fields[4].Value}, {fields[5].Value}";
    }

    // Orders can surround a generated place name with two independent fragments.
    private string? TranslateMission(string text)
    {
        string prefix = "", suffix = "";
        foreach (var (part, translation) in missionParts)
        {
            if (text.Length > part.Length && text.StartsWith(part, StringComparison.Ordinal)
                && char.IsWhiteSpace(text[part.Length]))
            {
                prefix = translation + " ";
                text = text[part.Length..].TrimStart();
                break;
            }
        }
        foreach (var (part, translation) in missionParts)
        {
            if (text.Length > part.Length && text.EndsWith(part, StringComparison.Ordinal)
                && char.IsWhiteSpace(text[text.Length - part.Length - 1]))
            {
                suffix = " " + translation;
                text = text[..^part.Length].TrimEnd();
                break;
            }
        }
        if (prefix.Length == 0 && suffix.Length == 0)
            return null;

        var place = text.TrimEnd('.', ',', '!', '?');
        var name = place.TrimEnd();
        // A target after an introductory phrase can have a different form from a heading.
        var inline = prefix.Length == 0 ? null : lines.GetValueOrDefault(("", "MissionText", name));
        return prefix + (inline ?? MissionTarget(name)) + text[place.Length..] + suffix;
    }

    private static readonly Regex InventoryValue = new(@"^(\s*)(.*?)(\s+[\d.,]+ lb)$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));
    private static readonly Regex WeaponPrice = new(@"^(.+?)\s*for\s+(\d+)\$$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));
    private static readonly Regex EquipmentWeight = new(@"^(.*?)(,\s+[\d.,]+)Lb$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));
    private static readonly Regex EquipmentCondition = new(@" [0-9]+%$",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));
    private static readonly Regex BuildStatistic = new(@"\G([^:,\r\n]+): (\d+)(kW)?,\s*",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));

    private string? TranslateBuildInfo(string text)
    {
        int descriptionStart = 0;
        var statistics = new List<string>();
        foreach (Match match in BuildStatistic.Matches(text))
        {
            if (!lines.TryGetValue(("", BuildInfo, match.Groups[1].Value), out var caption))
                break;
            string unit = match.Groups[3].Success ? " кВт" : "";
            statistics.Add(caption + ": " + match.Groups[2].Value + unit);
            descriptionStart = match.Index + match.Length;
        }

        if (statistics.Count == 0)
            return null;

        string description = text[descriptionStart..];
        string summary = string.Join(", ", statistics);
        return description.Length == 0 ? summary
            : summary + "\n" + lines.GetValueOrDefault(("", BuildInfo, description), description);
    }

    private string? TranslateEquipmentCaption(string text)
    {
        int newline = text.IndexOf('\n');
        if (newline < 0)
            return null;

        string item = text[..newline].TrimEnd();
        var weight = EquipmentWeight.Match(item);
        if (weight.Success)
            item = weight.Groups[1].Value;
        if (!TryEquipmentName(item, out var name))
            return null;

        string effect = text[(newline + 1)..].Trim();
        var condition = EquipmentCondition.Match(effect);
        if (condition.Success)
            effect = effect[..condition.Index];
        effect = lines.GetValueOrDefault(("", CharacterEquipment, effect), effect);
        string weightText = weight.Success ? weight.Groups[2].Value + " фнт." : "";
        return name + weightText + "\n" + effect + condition.Value;
    }

    private bool TryEquipmentName(string item, out string? translation) =>
        lines.TryGetValue(("", CharacterEquipment, item), out translation) ||
        lines.TryGetValue(("", "", item), out translation);

    private string? TranslateWeaponSupply(string text)
    {
        int separator = text.IndexOf(' ');
        if (separator <= 0)
            return null;

        string verb = text[..separator].ToLowerInvariant();
        if (!lines.TryGetValue(("", "WeaponSupplyUI/Action", verb), out var action))
            return null;

        string item = text[(separator + 1)..].Trim();
        if (verb is "buy" or "sell")
        {
            // The game can concatenate the model and "for" without a space.
            var price = WeaponPrice.Match(item);
            if (!price.Success)
                return null;

            item = price.Groups[1].Value;
            TryEquipmentName(item, out var itemName);
            return string.Format(action, itemName ?? item, price.Groups[2].Value);
        }

        TryEquipmentName(item, out var name);
        return string.Format(action, name ?? item);
    }

    private string? TranslateFields(string source, string objectName)
    {
        var rows = source.Replace("\r\n", "\n").Split('\n');
        bool modified = false;
        for (int i = 0; i < rows.Length; i++)
        {
            string row = rows[i];
            int colon = row.IndexOf(':');
            if (colon <= 0)
                continue;
            string field = row[..colon].Trim();
            if (!statLabels.TryGetValue(field, out var title) &&
                !(objectName == CharacterSkills && TryEquipmentName(field, out title)))
                continue;
            string value = row[(colon + 1)..];
            if (objectName == "InventoryMainText")
            {
                var match = InventoryValue.Match(value);
                if (match.Success)
                {
                    var item = match.Groups[2].Value;
                    value = match.Groups[1].Value + (TryEquipmentName(item.Trim(), out var name) ? name : item) +
                        match.Groups[3].Value.Replace(" lb", " фнт.");
                }
                else if (value.EndsWith(" lb", StringComparison.Ordinal))
                    value = value[..^3] + " фнт.";
            }
            else if (objectName == CharacterSummary)
                value = TranslateCharacterValue(field, value);

            if (objectName is CharacterSummary or CharacterSkills && value.Length > 0 && !char.IsWhiteSpace(value[0]))
                value = " " + value;
            rows[i] = title + ":" + value;
            modified = true;
        }
        return modified ? string.Join("\n", rows) : null;
    }

    private string TranslateCharacterValue(string field, string value)
    {
        string text = value.Trim();
        if (field == "Region")
        {
            const string counter = "VP: ";
            int split = text.LastIndexOf(counter, StringComparison.Ordinal);
            if (split >= 0)
            {
                string region = text[..split].TrimEnd();
                string points = statLabels.GetValueOrDefault("VP", "VP") + ": " + text[(split + counter.Length)..];
                string name = region.Length == 0 ? "—" : CharacterName(region);
                return " " + name + "  " + points;
            }
        }

        if (text.Length == 0)
            return value;
        if (field == "Rank" && lines.TryGetValue(("", "CommanderNameText", text), out var rank))
            return " " + rank;
        if (field is "Region" or "Corps" or "Rank" or "Deployment" or "Home state" or "Birthplace")
            return " " + CharacterName(text);
        return value;
    }

    private string CharacterName(string text)
    {
        if (lines.TryGetValue(("", CharacterSummary, text), out var translation) ||
            lines.TryGetValue(("", "", text), out translation))
            return translation;
        return text;
    }

    private static string Normalize(string value) => value.Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    private static IEnumerable<string[]> Rows(string file)
    {
        if (!File.Exists(file))
            yield break;
        foreach (string line in File.ReadLines(file))
        {
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                continue;
            yield return line.Split('\t').Select(field => field.Replace(@"\n", "\n")).ToArray();
        }
    }
}
