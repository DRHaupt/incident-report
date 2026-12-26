using System.Globalization;
using System.Text.RegularExpressions;

namespace FieldMap.Core.Data;

/// <summary>
/// Opening hours of a place (AED cabinets in locked buildings, mostly), read from OpenStreetMap's opening_hours tag
/// or the hours column of an AED list: "24/7", "Mo-Fr 08:00-17:00; Sa 10:00-14:00", "Mon-Fri 8am-5pm, Sat 10-2",
/// "M-F 8-5", "Daily 6:00-22:00", "Sun closed". Text it doesn't fully understand ("school hours", public holiday
/// rules, months) gives null, so nothing is ever shown as open or closed on a guess.
/// </summary>
public sealed partial class OpeningHours
{
    public const int Week = 7 * 1440;

    private OpeningHours(string text, bool always, List<(int Start, int End)> ranges)
    {
        Text = text;
        Always = always;
        Ranges = ranges;
    }

    /// <summary>The text it was read from.</summary>
    public string Text { get; }

    public bool Always { get; }

    /// <summary>Open periods in minutes from Monday 00:00 (0–10080), sorted and merged.</summary>
    public IReadOnlyList<(int Start, int End)> Ranges { get; }

    /// <summary>The hours of an AED or other POI: opening_hours, else the AED list's hours/access text when it reads as hours.</summary>
    public static OpeningHours? ForPlace(IReadOnlyDictionary<string, string>? props)
    {
        if (props == null)
            return null;
        foreach (var key in new[] { "opening_hours", "hours", "access" })
            if (props.TryGetValue(key, out var v) && Parse(v) is { } h)
                return h;
        return null;
    }

    public static OpeningHours? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 300)
            return null;
        var original = text.Trim();
        var s = Normalize(original);
        if (AlwaysRx().IsMatch(s))
            return new OpeningHours(original, true, new() { (0, Week) });

        var days = new List<(int Start, int End)>?[7];
        List<int>? ruleDays = null;
        var ruleTimes = new List<(int Start, int End)>();
        bool ruleOff = false, any = false, holiday = false;

        void Apply()
        {
            if (ruleTimes.Count == 0 && !ruleOff)
                return;
            foreach (var d in ruleDays ?? Enumerable.Range(0, 7).ToList())
            {
                // A later rule replaces earlier ones for its days ("Mo-Su 08:00-20:00; Su off").
                days[d] = new List<(int, int)>();
                if (!ruleOff)
                    foreach (var (a, b) in ruleTimes)
                        days[d]!.Add((a, b));
            }
            any = true;
            ruleDays = null;
            ruleTimes = new();
            ruleOff = false;
        }

        foreach (Match m in TokenRx().Matches(s))
        {
            var g = m.Groups;
            if (g["junk"].Success)
                return null; // a word it doesn't know: don't guess
            if (g["ph"].Success)
            {
                // Public and school holiday rules ("PH off") can't be known here: leave them out.
                Apply();
                holiday = true;
                continue;
            }
            if (g["dayrange"].Success || g["day"].Success || g["mf"].Success || g["kw"].Success)
            {
                if (ruleTimes.Count > 0 || ruleOff)
                    Apply();
                holiday = false;
                ruleDays ??= new List<int>();
                if (g["mf"].Success)
                    ruleDays.AddRange(new[] { 0, 1, 2, 3, 4 });
                else if (g["kw"].Success)
                    ruleDays.AddRange(g["kw"].Value switch
                    {
                        "weekdays" => new[] { 0, 1, 2, 3, 4 },
                        "weekends" or "weekend" => new[] { 5, 6 },
                        _ => new[] { 0, 1, 2, 3, 4, 5, 6 } // daily, every day, 7 days
                    });
                else if (g["dayrange"].Success)
                {
                    int a = Day(g["d1"].Value), b = Day(g["d2"].Value);
                    for (var d = a; ; d = (d + 1) % 7)
                    {
                        ruleDays.Add(d);
                        if (d == b)
                            break;
                    }
                }
                else
                    ruleDays.Add(Day(g["day"].Value));
            }
            else if (holiday)
                continue;
            else if (g["range"].Success)
            {
                if (Minutes(g["t1"].Value) is not { } a || Minutes(g["t2"].Value) is not { } b)
                    return null;
                // "8-5" (no am/pm): the end is in the afternoon.
                if (b <= a && b <= 12 * 60 && !HasAmPm(g["t2"].Value) && !g["t2"].Value.Contains(':') && !HasAmPm(g["t1"].Value))
                    b += 12 * 60;
                ruleTimes.Add((a, b));
            }
            else if (g["off"].Success)
                ruleOff = true;
        }
        Apply();
        if (!any)
            return null;

        var ranges = new List<(int Start, int End)>();
        for (var d = 0; d < 7; d++)
            foreach (var (a, b) in days[d] ?? new())
            {
                int start = d * 1440 + a, end = d * 1440 + b;
                if (b <= a)
                    end += 1440; // past midnight
                if (end <= Week)
                    ranges.Add((start, end));
                else
                {
                    ranges.Add((start, Week));
                    ranges.Add((0, end - Week));
                }
            }
        var merged = Merge(ranges);
        return new OpeningHours(original, merged.Count == 1 && merged[0] == (0, Week), merged);
    }

    /// <summary>Open at this local time (the place's local time; on a phone or PC in the same area, its clock).</summary>
    public bool IsOpen(DateTime local) => Always || Ranges.Any(r => r.Start <= MinuteOfWeek(local) && MinuteOfWeek(local) < r.End);

    /// <summary>When it next opens or closes after this local time; null when it never changes (always open, never open).</summary>
    public DateTime? NextChange(DateTime local)
    {
        if (Always || Ranges.Count == 0)
            return null;
        var m = MinuteOfWeek(local);
        // Two weeks of periods so one that runs over Sunday midnight into Monday is seen whole.
        var two = Merge(Ranges.Concat(Ranges.Select(r => (r.Start + Week, r.End + Week))).ToList());
        foreach (var (a, b) in two)
        {
            if (a <= m && m < b)
                return local.AddMinutes(b - m);
            if (a > m)
                return local.AddMinutes(a - m);
        }
        return null;
    }

    /// <summary>"Open 24/7", "Open now · closes 17:00", "Closed now · opens Mon 08:00".</summary>
    public string Describe(DateTime local)
    {
        if (Always)
            return "Open 24/7";
        if (Ranges.Count == 0)
            return "Closed (listed as never open)";
        var open = IsOpen(local);
        var next = NextChange(local);
        if (next is not { } n)
            return open ? "Open now" : "Closed now";
        var mins = (n - local).TotalMinutes;
        var when = mins <= 60 ? $"in {Math.Max(1, (int)Math.Round(mins))} min"
            : n.Date == local.Date ? n.ToString("HH:mm", CultureInfo.InvariantCulture)
            : n.Date == local.Date.AddDays(1) ? "tomorrow " + n.ToString("HH:mm", CultureInfo.InvariantCulture)
            : n.ToString("ddd HH:mm", CultureInfo.InvariantCulture);
        return open ? $"Open now · closes {when}" : $"Closed now · opens {when}";
    }

    public static int MinuteOfWeek(DateTime local) => ((int)local.DayOfWeek + 6) % 7 * 1440 + local.Hour * 60 + local.Minute;

    private static List<(int Start, int End)> Merge(List<(int Start, int End)> ranges)
    {
        var list = new List<(int Start, int End)>();
        foreach (var r in ranges.Where(r => r.End > r.Start).OrderBy(r => r.Start))
        {
            if (list.Count > 0 && r.Start <= list[^1].End)
                list[^1] = (list[^1].Start, Math.Max(list[^1].End, r.End));
            else
                list.Add(r);
        }
        return list;
    }

    private static string Normalize(string s)
    {
        s = s.ToLowerInvariant().Replace('–', '-').Replace('—', '-').Replace("a.m.", "am").Replace("p.m.", "pm");
        s = Regex.Replace(s, @"\s+(to|through|thru|until|till)\s+", "-");
        s = Regex.Replace(s, @"\b(noon)\b", "12:00pm");
        s = Regex.Replace(s, @"\b(midnight)\b", "24:00");
        return s;
    }

    private static int Day(string s) => s[..2] switch
    {
        "mo" => 0, "tu" => 1, "we" => 2, "th" => 3, "fr" => 4, "sa" => 5, _ => 6
    };

    private static bool HasAmPm(string t) => t.Contains("am") || t.Contains("pm");

    private static int? Minutes(string t)
    {
        var m = Regex.Match(t, @"^(\d{1,2})(?:[:.h](\d{2}))?\s*(am|pm)?$");
        if (!m.Success)
            return null;
        int h = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), min = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) : 0;
        if (m.Groups[3].Value == "pm" && h < 12) h += 12;
        if (m.Groups[3].Value == "am" && h == 12) h = 0;
        if (h > 24 || min > 59 || (h == 24 && min > 0))
            return null;
        return h * 60 + min;
    }

    // "24/7", "24 hours", "24h", "open 24 hours, 7 days a week", "always open", "mo-su 00:00-24:00"
    [GeneratedRegex(@"^(open\s+)?(24\s*/\s*7|24\s*(hours?|hrs?|h)(\s*(a|per)\s*day)?(\s*[,/]?\s*7\s*days(\s*(a|per)\s*week)?)?|always(\s+open)?|(mo-su\s+)?00:00-24:00)\.?$")]
    private static partial Regex AlwaysRx();

    private const string DayName = @"(?:mon(?:day)?|mo|tue(?:s(?:day)?)?|tu|wed(?:s|nesday)?|we|thu(?:r(?:s(?:day)?)?)?|th|fri(?:day)?|fr|sat(?:urday)?|sa|sun(?:day)?|su)";
    private const string Time = @"(?:\d{1,2}(?:[:.h]\d{2})?\s*(?:am|pm)?)";

    [GeneratedRegex(
        @"(?<mf>\bm\s*-\s*f\b)" +
        @"|(?<dayrange>\b(?<d1>" + DayName + @")\s*-\s*(?<d2>" + DayName + @")\b)" +
        @"|(?<range>(?<t1>" + Time + @")\s*-\s*(?<t2>" + Time + @"))" +
        @"|(?<kw>\b(?:weekdays|weekends?|daily|every\s*day|everyday|7\s*days(?:\s*(?:a|per)\s*week)?)\b)" +
        @"|(?<day>\b" + DayName + @"\b)" +
        @"|(?<off>\b(?:off|closed)\b)" +
        @"|(?<ph>\b(?:ph|sh)\b)" +
        @"|(?<skip>\b(?:and|open|from|hours|hrs)\b|[,;:&/\s.()]+)" +
        @"|(?<junk>[a-z]+|\d+|\S)")]
    private static partial Regex TokenRx();
}
