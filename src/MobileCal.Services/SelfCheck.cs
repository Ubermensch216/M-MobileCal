using DeskCal.Core;
using DeskCal.Core.Calendars;
using DeskCal.Data;
using DeskCal.Sync;

namespace MobileCal.Services;

public sealed record CheckResult(string Group, string Name, string Expected, string Actual)
{
    public bool Passed => Expected == Actual;
}

/// <summary>
/// The P0 "self check" screen: values that must come out exactly as on the desktop (M-DeskCal's tests pin the same values), so a
/// difference in the phone's runtime (calendar tables, globalization, SQLite) shows up before it splits the shared calendar.
/// </summary>
public static class SelfCheck
{
    public static IReadOnlyList<CheckResult> Run(IReadOnlyDictionary<string, string>? syncFixtures = null)
    {
        var r = new List<CheckResult>();
        Calendar(r);
        Holidays(r);
        Recurrence(r);
        Database(r);
        if (syncFixtures is not null) SyncFormat(r, syncFixtures);
        return r;
    }

    private static void Calendar(List<CheckResult> r)
    {
        // same rows as M-DeskCal CalendarTests.Known_conversions / Leap_month_is_flagged_and_keeps_the_month_number
        foreach (var (solar, lunar) in new[]
                 {
                     (new DateOnly(2026, 2, 17), "2026-1-1"), (new DateOnly(2025, 1, 29), "2025-1-1"), (new DateOnly(2024, 9, 17), "2024-8-15"),
                     (new DateOnly(2026, 9, 25), "2026-8-15"), (new DateOnly(2026, 1, 5), "2025-11-17"),
                 })
        {
            string actual = KoreanLunar.TryFromSolar(solar, out var l) ? $"{l.Year}-{l.Month}-{l.Day}" : "변환 실패";
            r.Add(new("음력", $"{solar:yyyy-MM-dd} → 음력", lunar, actual));
        }
        r.Add(new("음력", "2023-03-22 윤달 표시", "윤2.1", KoreanLunar.TryFromSolar(new DateOnly(2023, 3, 22), out var leap) ? leap.ToShortString() : "변환 실패"));
        r.Add(new("음력", "음력 2023 윤2.1 → 양력", "2023-03-22", Fmt(KoreanLunar.ToSolar(2023, 2, 1, leapMonth: true))));
        r.Add(new("음력", "음력 2024 윤2.1 (없음)", "없음", Fmt(KoreanLunar.ToSolar(2024, 2, 1, leapMonth: true))));

        // CalendarTests.Ipchun_date_and_time checks the published minute within a tolerance; here the exact value M-DeskCal computes
        // on the PC is pinned (to the second), because what matters is that the phone computes the same as the PC.
        foreach (var (y, expected) in new[] { (2024, "2024-02-04 17:26:00"), (2025, "2025-02-03 23:10:00"), (2026, "2026-02-04 05:01:00") })
        {
            var term = SolarTerms.ForYear(y).FirstOrDefault(t => t.Name == "입춘");
            r.Add(new("절기", $"{y} 입춘 (KST)", expected, term is null ? "없음" : term.Kst.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)));
        }
        r.Add(new("절기", "연간 절기 수 2026", "24", SolarTerms.ForYear(2026).Count.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static void Holidays(List<CheckResult> r)
    {
        var h = new KoreanHolidays();
        // CalendarTests.Full_day_off_list_2026 / _2025
        r.Add(new("공휴일", "2026 쉬는 날", "1/1 2/16 2/17 2/18 3/1 3/2 5/5 5/24 5/25 6/3 6/6 8/15 8/17 9/24 9/25 9/26 10/3 10/5 10/9 12/25", DayOffs(h, 2026)));
        r.Add(new("공휴일", "2025 쉬는 날", "1/1 1/27 1/28 1/29 1/30 3/1 3/3 5/5 5/6 6/3 6/6 8/15 10/3 10/5 10/6 10/7 10/8 10/9 12/25", DayOffs(h, 2025)));
        r.Add(new("공휴일", "2027 설날 (음 1.1)", "2027-02-07", Fmt(KoreanLunar.ToSolar(2027, 1, 1))));
    }

    private static void Recurrence(List<CheckResult> r)
    {
        var start = new DateOnly(2026, 1, 30);
        r.Add(new("반복", "월말 3회 (2026-01-30부터)", "2026-01-31 2026-02-28 2026-03-31",
            Join(RecurrenceExpander.Generate(new RecurrenceRule { Kind = RepeatKind.MonthLastDay }, start).Take(3))));
        var h = new KoreanHolidays();
        r.Add(new("반복", "법정 근무일 (2026-02-13부터 3회)", "2026-02-13 2026-02-19 2026-02-20",
            Join(RecurrenceExpander.Generate(new RecurrenceRule { Kind = RepeatKind.LegalWorkDay }, new DateOnly(2026, 2, 13), h.IsDayOff).Take(3))));
        r.Add(new("반복", "에빙하우스 (2026-03-02)", "2026-03-02 2026-03-03 2026-03-04 2026-03-06 2026-03-09 2026-03-17 2026-04-01",
            Join(RecurrenceExpander.Generate(new RecurrenceRule { Kind = RepeatKind.Ebbinghaus }, new DateOnly(2026, 3, 2)).Take(10))));
        r.Add(new("반복", "음력 매년 (음 1.1, 2026부터 2회)", "2026-02-17 2027-02-07",
            Join(RecurrenceExpander.Generate(new RecurrenceRule { Kind = RepeatKind.LunarYearly }, new DateOnly(2026, 2, 17)).Take(2))));
    }

    private static void Database(List<CheckResult> r)
    {
        string dir = Path.Combine(Path.GetTempPath(), "mobilecal-selfcheck-" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new DeskCalDb(Path.Combine(dir, "check.db"));
            Directory.CreateDirectory(dir);
            db.Migrate();
            r.Add(new("데이터", "SQLite 스키마 생성", "ok", db.SchemaVersion() > 0 ? "ok" : $"v{db.SchemaVersion()}"));
            var items = new ItemRepository(db, new SystemClock());
            var it = items.Add("2026-03-01", "한글 저장 확인 — 가나다 ✓");
            r.Add(new("데이터", "한글 저장·읽기", "한글 저장 확인 — 가나다 ✓", items.Get(it.Id)?.Content ?? "없음"));
            var probe = items.Add("2026-03-02", "주간회의 준비");
            var hits = SearchEngine.Search([probe], [], new SearchQuery("회의")).Count == 1 ? "찾음" : "못 찾음";
            r.Add(new("데이터", "한글 부분 검색 (\"회의\" in \"주간회의\")", "찾음", hits));
        }
        catch (Exception ex) { r.Add(new("데이터", "SQLite", "ok", ex.GetType().Name + ": " + ex.Message)); }
        finally { TryDelete(dir); }
    }

    /// <summary>The golden files of M-DeskCal's sync format (relative path → exact text): read → write must give the same bytes.</summary>
    private static void SyncFormat(List<CheckResult> r, IReadOnlyDictionary<string, string> files)
    {
        var docs = new List<SyncDoc>();
        int same = 0, total = 0;
        var bad = new List<string>();
        foreach (var (rel, text) in files.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (CalendarFolderLayout.KindOfPath(rel) is not { } kind) continue;
            total++;
            try
            {
                var doc = CalendarSnapshot.ParseRemote(kind, text);
                docs.Add(doc);
                if (doc.Text == text && CalendarFolderLayout.PathFor(doc.Key) == rel) same++; else bad.Add(rel);
            }
            catch (FormatException ex) { bad.Add(rel + " (" + ex.Message + ")"); }
        }
        r.Add(new("동기화 형식", $"정답 파일 읽기→쓰기 ({total}개)", "모두 같음", bad.Count == 0 && total > 0 ? "모두 같음" : "다름: " + string.Join(", ", bad)));

        string dir = Path.Combine(Path.GetTempPath(), "mobilecal-format-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var db = new DeskCalDb(Path.Combine(dir, "format.db"));
            db.Migrate();
            var snap = new CalendarSnapshot(db, new SystemClock(), Path.Combine(dir, "holidays.json"));
            snap.Apply(docs, [], new Dictionary<string, string>());
            var back = snap.Collect().Docs;
            var differ = docs.Where(d => !back.TryGetValue(d.Key, out var b) || b.Hash != d.Hash).Select(d => d.Key).ToList();
            r.Add(new("동기화 형식", "DB 왕복 후 해시", "모두 같음", differ.Count == 0 ? "모두 같음" : "다름: " + string.Join(", ", differ)));
        }
        catch (Exception ex) { r.Add(new("동기화 형식", "DB 왕복", "모두 같음", ex.GetType().Name + ": " + ex.Message)); }
        finally { TryDelete(dir); }
    }

    private static string DayOffs(KoreanHolidays h, int year) =>
        string.Join(" ", h.ForYear(year).Where(x => x.IsDayOff).Select(x => x.Date).Distinct().Order().Select(d => $"{d.Month}/{d.Day}"));

    private static string Join(IEnumerable<DateOnly> days) => string.Join(" ", days.Select(d => Fmt(d)));

    private static string Fmt(DateOnly? d) => d?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "없음";

    private static void TryDelete(string dir)
    {
        try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
