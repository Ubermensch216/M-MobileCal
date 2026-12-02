using DeskCal.Core;
using DeskCal.Core.Calendars;
using DeskCal.Data;

namespace MobileCal.Services;

/// <summary>
/// The composition root of the phone app: one database file and the M-DeskCal repositories over it, wired the same way the
/// desktop app wires them (App.xaml.cs), so that both devices compute the same calendar. Everything here is plain .NET;
/// the Android project only adds screens and platform glue.
/// </summary>
public sealed class AppServices
{
    public AppServices(string dataDir, IClock? clock = null)
    {
        DataDir = dataDir;
        Directory.CreateDirectory(dataDir);
        Clock = clock ?? new SystemClock();
        Db = new DeskCalDb(Path.Combine(dataDir, "deskcal.db"));
        Db.Migrate();
        Settings = new SettingsStore(Db);
        Days = LoadDays();

        Func<DateOnly, bool> isDayOff = d => Days.Holidays.IsDayOff(d);      // public holidays only (same as the desktop)
        IsDayOff = isDayOff;
        Items = new ItemRepository(Db, Clock);
        Events = new EventRepository(Db, Clock);
        Reminders = new ReminderRepository(Db, Clock);
        Countdowns = new CountdownRepository(Db, Clock);
        Notes = new NoteRepository(Db, Clock);
        Timetable = new TimetableRepository(Db, Clock);
        History = new HistoryRepository(Db, Clock);
        Tags = new TagRepository(Db, Clock);
        ItemSeries = new ItemSeriesRepository(Db, Clock, isDayOff);
        EventSeries = new EventSeriesService(Db, Clock, isDayOff);
        ReminderProcessor = new ReminderProcessor(Db, Clock, isDayOff);
        Search = new SearchService(Items, Events, isDayOff, Tags);
    }

    public string DataDir { get; }
    public string DbPath => Db.Path;
    public string HolidaysPath => Path.Combine(DataDir, "holidays.json");
    public string BackupDir => Path.Combine(DataDir, "backup");
    public string SyncDir => Path.Combine(DataDir, "git-sync");

    public IClock Clock { get; }
    public DeskCalDb Db { get; }
    public SettingsStore Settings { get; }
    public KoreanDays Days { get; private set; }
    public Func<DateOnly, bool> IsDayOff { get; }

    public ItemRepository Items { get; }
    public EventRepository Events { get; }
    public ReminderRepository Reminders { get; }
    public CountdownRepository Countdowns { get; }
    public NoteRepository Notes { get; }
    public TimetableRepository Timetable { get; }
    public HistoryRepository History { get; }
    public TagRepository Tags { get; }
    public ItemSeriesRepository ItemSeries { get; }
    public EventSeriesService EventSeries { get; }
    public ReminderProcessor ReminderProcessor { get; }
    public SearchService Search { get; }

    public CalendarSnapshot NewSnapshot() => new(Db, Clock, HolidaysPath);

    /// <summary>Today in the device's local time zone (event times are stored as local wall-clock strings, like on the desktop).</summary>
    public DateOnly Today => DateOnly.FromDateTime(LocalNow);

    public DateTime LocalNow => DateTimeOffset.FromUnixTimeMilliseconds(Clock.NowMs).LocalDateTime;

    /// <summary>Raised after anything changed the calendar (an edit here or a sync), so screens, the widget and alarms refresh.</summary>
    public event Action? CalendarChanged;

    public void NotifyChanged() => CalendarChanged?.Invoke();

    /// <summary>Re-read holidays.json (a sync may have changed it).</summary>
    public void ReloadHolidays() => Days = LoadDays();

    /// <summary>Create the occurrences of repeating to-dos that came into range (the desktop does this on start and on day change).</summary>
    public int ExtendSeries() => ItemSeries.Extend(Today);

    private KoreanDays LoadDays() => new(HolidayOverrideFile.Load(HolidaysPath).Overrides);
}
