using IslandX.Core;
using Xunit;

namespace IslandX.Tests;

/// <summary>Repeating note reminders ("remind every day 9am stand-up"), Snooze and Done.</summary>
public class NoteReminderRepeatTests
{
    /// <summary>Tuesday 10 March 2026, 13:20.</summary>
    static readonly DateTime Now = new(2026, 3, 10, 13, 20, 0);

    const int All = 0b111_1111, Weekdays = 0b011_1110;

    static int Days(params DayOfWeek[] days) => days.Aggregate(0, (mask, d) => mask | 1 << (int)d);

    public static TheoryData<string, DateTime, int, string> Repeating => new()
    {
        { "remind every day 9am stand-up", new(2026, 3, 11, 9, 0, 0), All, "stand-up" }, // 9 has passed today.
        { "remind every day at 3pm tea", new(2026, 3, 10, 15, 0, 0), All, "tea" },
        { "remind daily 18:30 walk", new(2026, 3, 10, 18, 30, 0), All, "walk" },
        { "Remind me everyday at 9:15 am to take meds", new(2026, 3, 11, 9, 15, 0), All, "take meds" },
        { "remind every monday 10am report", new(2026, 3, 16, 10, 0, 0), Days(DayOfWeek.Monday), "report" },
        { "remind every tuesday 10am report", new(2026, 3, 17, 10, 0, 0), Days(DayOfWeek.Tuesday), "report" }, // Today's has passed: next week.
        { "remind every Tue 2pm sync", new(2026, 3, 10, 14, 0, 0), Days(DayOfWeek.Tuesday), "sync" },
        { "remind every weekday 9am stand-up", new(2026, 3, 11, 9, 0, 0), Weekdays, "stand-up" },
        { "remind weekends 10am long run", new(2026, 3, 14, 10, 0, 0), Days(DayOfWeek.Saturday, DayOfWeek.Sunday), "long run" },
        { "remind every mon, wed and fri 7am gym", new(2026, 3, 11, 7, 0, 0), Days(DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday), "gym" },
        { "remind every sat/sun 8am pancakes", new(2026, 3, 14, 8, 0, 0), Days(DayOfWeek.Saturday, DayOfWeek.Sunday), "pancakes" },
        { "remind 9am every day - stand-up", new(2026, 3, 11, 9, 0, 0), All, "stand-up" },
        { "[ ] remind every thurs 5pm bins out", new(2026, 3, 12, 17, 0, 0), Days(DayOfWeek.Thursday), "bins out" },
        { "• remind every fridays 6pm leave", new(2026, 3, 13, 18, 0, 0), Days(DayOfWeek.Friday), "leave" },
        { "remind every day 12am backup", new(2026, 3, 11, 0, 0, 0), All, "backup" },
    };

    [Theory]
    [MemberData(nameof(Repeating))]
    public void Parse_Repeating(string line, DateTime at, int days, string text)
    {
        Assert.Equal(DayOfWeek.Tuesday, Now.DayOfWeek);
        var r = NoteReminder.Parse(line, Now);
        Assert.NotNull(r);
        Assert.True(r.Repeats);
        Assert.Equal(at, r.At);
        Assert.Equal(days, r.RepeatDays);
        Assert.Equal(text, r.Text);
    }

    [Theory]
    [InlineData("remind every 20 min tea")]
    [InlineData("remind every day in 20 min tea")]
    [InlineData("remind every blursday 9am nothing")]
    [InlineData("remind every day stand-up")]
    [InlineData("[x] remind every day 9am stand-up")]
    public void Parse_IgnoresRepeatsItCannotKeep(string line) => Assert.Null(NoteReminder.Parse(line, Now));

    [Fact]
    public void Parse_EveryInTheTextIsNotARepeat()
    {
        var r = NoteReminder.Parse("remind 3pm every one in the team", Now);
        Assert.NotNull(r);
        Assert.False(r.Repeats);
        Assert.Equal("every one in the team", r.Text);
        Assert.False(NoteReminder.Parse("remind in 20 min tea", Now)!.Repeats);
    }

    [Fact]
    public void Repeat_ComesBackOnItsNextDay()
    {
        var note = new Note { Text = "remind every weekday 9am stand-up" };
        NoteReminder.Sync(note, Now);
        var state = Assert.Single(note.Reminders);
        Assert.Equal(new DateTime(2026, 3, 11, 9, 0, 0), state.At);

        var fired = new DateTime(2026, 3, 13, 9, 0, 10); // Friday, shown by the 15-second timer.
        state.At = new DateTime(2026, 3, 13, 9, 0, 0);
        var (due, text) = Assert.Single(NoteReminder.Due(note, fired));
        Assert.Equal("stand-up", text);
        NoteReminder.Advance(due, fired);
        Assert.False(state.Shown);
        Assert.Equal(new DateTime(2026, 3, 16, 9, 0, 0), state.At); // Over the weekend to Monday.
        Assert.Empty(NoteReminder.Due(note, fired.AddMinutes(30)));
    }

    [Fact]
    public void Advance_ShowsAOneOffOnce()
    {
        var note = new Note { Text = "remind in 20 min tea" };
        NoteReminder.Sync(note, Now);
        var state = note.Reminders[0];
        NoteReminder.Advance(state, Now.AddMinutes(20));
        Assert.True(state.Shown);
        Assert.Empty(NoteReminder.Due(note, Now.AddDays(1)));
    }

    [Fact]
    public void Advance_MissedRepeatSkipsToItsNextTime()
    {
        // IslandX was off for three days: the missed ones are skipped, not shown late.
        var state = new NoteReminderState { Line = "remind every day 9am stand-up", At = new DateTime(2026, 3, 7, 9, 0, 0) };
        NoteReminder.Advance(state, Now);
        Assert.Equal(new DateTime(2026, 3, 11, 9, 0, 0), state.At);
        Assert.False(state.Shown);
    }

    [Fact]
    public void NextOn_AroundMidnightAndTheNewYear()
    {
        var newYearsEve = new DateTime(2026, 12, 31, 23, 59, 30);
        Assert.Equal(new DateTime(2027, 1, 1, 0, 0, 0), NoteReminder.Parse("remind every day 12am backup", newYearsEve)!.At);
        Assert.Equal(new DateTime(2027, 1, 1, 0, 0, 0), NoteReminder.Parse("remind every day 0:00 backup", newYearsEve)!.At);
        Assert.Equal(new DateTime(2027, 1, 1, 23, 59, 0), NoteReminder.Parse("remind every day 11:59 pm lock up", newYearsEve)!.At);

        // Exactly at midnight: today's has come, so the next is tomorrow's.
        var midnight = new DateTime(2027, 1, 1, 0, 0, 0);
        Assert.Equal(midnight.AddDays(1), NoteReminder.NextOn(All, TimeSpan.Zero, midnight));
        Assert.Equal(midnight, NoteReminder.NextOn(All, TimeSpan.Zero, midnight.AddTicks(-1)));

        // Shown just after midnight, it moves on a whole day.
        var state = new NoteReminderState { Line = "remind every day 12am backup", At = midnight };
        NoteReminder.Advance(state, midnight.AddSeconds(10));
        Assert.Equal(midnight.AddDays(1), state.At);

        // Friday 1 January 2027 at 23:30: the next Friday-only one is a week on.
        Assert.Equal(new DateTime(2027, 1, 8, 22, 0, 0), NoteReminder.NextOn(Days(DayOfWeek.Friday), TimeSpan.FromHours(22), new DateTime(2027, 1, 1, 23, 30, 0)));
    }

    [Theory]
    [InlineData(2026, 3, 7)]   // The night the US clocks go forward (8 March).
    [InlineData(2026, 3, 28)]  // Europe forward (29 March).
    [InlineData(2026, 10, 24)] // Europe back (25 October).
    [InlineData(2026, 10, 31)] // The US back (1 November).
    public void Repeat_KeepsItsClockTimeWhenTheClocksChange(int year, int month, int day)
    {
        // Calendar days on the wall clock: 9:00 stays 9:00, though that day is 23 or 25 hours long.
        var state = new NoteReminderState { Line = "remind every day 9am stand-up", At = new DateTime(year, month, day, 9, 0, 0) };
        NoteReminder.Advance(state, state.At.AddSeconds(10));
        Assert.Equal(new DateTime(year, month, day, 9, 0, 0).AddDays(1), state.At);
        NoteReminder.Advance(state, state.At.AddSeconds(10));
        Assert.Equal(new DateTime(year, month, day, 9, 0, 0).AddDays(2), state.At);
    }

    [Fact]
    public void Repeat_AtATimeTheClocksSkipOrRepeat()
    {
        // 2:30 doesn't happen the night the clocks go from 2:00 to 3:00: it is due once the clock reads 3:00.
        var note = new Note { Text = "remind every day 2:30am check the backup" };
        NoteReminder.Sync(note, new DateTime(2026, 3, 29, 1, 59, 0));
        Assert.Equal(new DateTime(2026, 3, 29, 2, 30, 0), note.Reminders[0].At);
        var (state, _) = Assert.Single(NoteReminder.Due(note, new DateTime(2026, 3, 29, 3, 0, 0)));
        NoteReminder.Advance(state, new DateTime(2026, 3, 29, 3, 0, 10));
        Assert.Equal(new DateTime(2026, 3, 30, 2, 30, 0), state.At);

        // 1:30 happens twice the night the clocks go back: shown the first time, it waits for tomorrow, not the second.
        note = new Note { Text = "remind every day 1:30am check the backup" };
        NoteReminder.Sync(note, new DateTime(2026, 10, 25, 1, 0, 0));
        (state, _) = Assert.Single(NoteReminder.Due(note, new DateTime(2026, 10, 25, 1, 30, 5)));
        NoteReminder.Advance(state, new DateTime(2026, 10, 25, 1, 30, 5));
        Assert.Empty(NoteReminder.Due(note, new DateTime(2026, 10, 25, 1, 59, 0)));
        Assert.Equal(new DateTime(2026, 10, 26, 1, 30, 0), state.At);
    }

    [Fact]
    public void Snooze_ShowsItAgainLater()
    {
        var note = new Note { Text = "remind in 20 min tea" };
        NoteReminder.Sync(note, Now);
        var shown = Now.AddMinutes(20);
        NoteReminder.Advance(note.Reminders[0], shown);

        Assert.True(NoteReminder.Snooze(note, "remind in 20 min tea", shown.AddMinutes(1)));
        Assert.Empty(NoteReminder.Due(note, shown.AddMinutes(10)));
        var (state, text) = Assert.Single(NoteReminder.Due(note, shown.AddMinutes(11)));
        Assert.Equal("tea", text);
        NoteReminder.Advance(state, shown.AddMinutes(11));
        Assert.Empty(NoteReminder.Due(note, shown.AddDays(1)));

        Assert.False(NoteReminder.Snooze(note, "remind 5pm something else", Now));
    }

    [Fact]
    public void Snooze_RepeatCarriesOnFromItsUsualTime()
    {
        var note = new Note { Text = "remind every day 9am stand-up" };
        var nine = new DateTime(2026, 3, 11, 9, 0, 0);
        NoteReminder.Sync(note, Now);
        var state = note.Reminders[0];
        NoteReminder.Advance(state, nine.AddSeconds(10));
        Assert.Equal(nine.AddDays(1), state.At);

        NoteReminder.Snooze(note, state.Line, nine.AddMinutes(1));
        Assert.Equal(nine.AddMinutes(11), state.At);
        Assert.Single(NoteReminder.Due(note, nine.AddMinutes(11)));
        NoteReminder.Advance(state, nine.AddMinutes(11));
        Assert.Equal(nine.AddDays(1), state.At);
    }

    [Fact]
    public void MarkDone_TicksTheLine()
    {
        const string text = "Today\n  [ ] remind 3pm call Ravi\nremind in 20 min tea\n• remind 9am gym";
        string done = NoteReminder.MarkDone(text, "[ ] remind 3pm call Ravi");
        Assert.Equal("Today\n  [x] remind 3pm call Ravi\nremind in 20 min tea\n• remind 9am gym", done);
        done = NoteReminder.MarkDone(done, "remind in 20 min tea");
        Assert.Equal("Today\n  [x] remind 3pm call Ravi\n[x] remind in 20 min tea\n• remind 9am gym", done);
        done = NoteReminder.MarkDone(done, "• remind 9am gym");
        Assert.EndsWith("\n[x] • remind 9am gym", done);
        Assert.Equal(done, NoteReminder.MarkDone(done, "remind 5pm not here"));

        // Ticked lines are checklist items, and never remind again.
        Assert.Equal(3, NoteFormat.Tasks(done).Count(t => t.Done));
        var note = new Note { Text = text };
        NoteReminder.Sync(note, Now);
        Assert.Equal(3, note.Reminders.Count);
        note.Text = done;
        Assert.True(NoteReminder.Sync(note, Now));
        Assert.Empty(note.Reminders);
    }

    [Fact]
    public void ActivityQueue_DropsAWaitingKind()
    {
        var q = new ActivityQueue();
        q.Push(new IslandActivity { Kind = "notereminder remind 3pm call Ravi" }, 0, islandOpen: false);
        q.Pause(10); // The island opened on it.
        q.Drop("notereminder remind 3pm call Ravi");
        Assert.Null(q.Next(20));
    }
}
