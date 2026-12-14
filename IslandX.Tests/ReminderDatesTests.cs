using IslandX.Core;

namespace IslandX.Tests;

public class ReminderDatesTests
{
    static readonly DateTime Now = new(2026, 3, 10, 13, 20, 0); // A Tuesday.

    [Theory]
    [InlineData("remind 25 Dec 9am cake", 2026, 12, 25, 9, 0, "cake")]
    [InlineData("remind 25th december 2027 9:30am cake", 2027, 12, 25, 9, 30, "cake")]
    [InlineData("remind on dec 25 18:00 cake", 2026, 12, 25, 18, 0, "cake")]
    [InlineData("remind Dec. 25, 2027 7pm cake", 2027, 12, 25, 19, 0, "cake")]
    [InlineData("remind 9am on 25 dec call mom", 2026, 12, 25, 9, 0, "call mom")]
    [InlineData("remind 1 Mar 9am rent", 2027, 3, 1, 9, 0, "rent")] // 1 March has gone this year: next year's.
    [InlineData("remind 10 Mar 9am bills", 2026, 3, 10, 9, 0, "bills")] // Today stays today even once 9:00 has passed, like "remind today 9am".
    [InlineData("remind 29 feb 9am leap", 2028, 2, 29, 9, 0, "leap")]
    [InlineData("[ ] remind 2 May 2026 3pm - send the report", 2026, 5, 2, 15, 0, "send the report")]
    public void Parse_Dates(string line, int year, int month, int day, int hour, int minute, string text)
    {
        var r = NoteReminder.Parse(line, Now);
        Assert.NotNull(r);
        Assert.Equal(new DateTime(year, month, day, hour, minute, 0), r.At);
        Assert.Equal(text, r.Text);
        Assert.False(r.Repeats);
    }

    [Theory]
    [InlineData("remind 31 feb 9am nothing")]
    [InlineData("remind 29 feb 2027 9am not a leap year")]
    [InlineData("remind every day 25 dec 9am two answers")]
    [InlineData("remind tomorrow 9am on 25 dec two answers")]
    [InlineData("remind 25 dec in 20 min two answers")]
    public void Parse_RejectsDatesThatDontWork(string line) => Assert.Null(NoteReminder.Parse(line, Now));

    [Fact]
    public void Parse_DateAfterTheTimeNeedsOn()
    {
        // Without "on", "2 may" after the time is just the reminder's text.
        var r = NoteReminder.Parse("remind 3pm 2 may be late", Now);
        Assert.NotNull(r);
        Assert.Equal(Now.Date.AddHours(15), r.At);
        Assert.Equal("2 may be late", r.Text);
    }

    [Theory]
    [InlineData(ReminderRepeat.Once, "remind 25 Dec 2026 9:30am call Ravi")]
    [InlineData(ReminderRepeat.Daily, "remind every day 9:30am call Ravi")]
    [InlineData(ReminderRepeat.Weekdays, "remind weekdays 9:30am call Ravi")]
    [InlineData(ReminderRepeat.Weekly, "remind every friday 9:30am call Ravi")]
    public void Line_UsesTheWordsPeopleType(ReminderRepeat repeat, string expected) =>
        Assert.Equal(expected, NoteReminder.Line(new DateTime(2026, 12, 25, 9, 30, 0), "  call\nRavi ", repeat));

    [Theory]
    [InlineData("call Ravi")]
    [InlineData("tomorrow's meeting prep")] // Would read as "tomorrow" without the " - ".
    [InlineData("to the bank")]
    [InlineData("on 3 jan send cards")]
    [InlineData("every day counts")]
    [InlineData("")]
    public void Line_ReadsBackToTheSameReminder(string text)
    {
        var at = new DateTime(2026, 12, 25, 0, 5, 0);
        foreach (var repeat in Enum.GetValues<ReminderRepeat>())
        {
            string line = NoteReminder.Line(at, text, repeat);
            var r = NoteReminder.Parse(line, Now);
            Assert.NotNull(r);
            Assert.Equal(text.Length > 0 ? text : "Reminder", r.Text);
            Assert.Equal(at.TimeOfDay, r.At.TimeOfDay);
            Assert.Equal(repeat != ReminderRepeat.Once, r.Repeats);
            if (repeat == ReminderRepeat.Once)
            {
                Assert.Equal(at, r.At);
            }
            if (repeat == ReminderRepeat.Weekly)
            {
                Assert.Equal(at.DayOfWeek, r.At.DayOfWeek);
            }
        }
    }

    [Theory]
    [InlineData("9", 9, 0)]
    [InlineData("9am", 9, 0)]
    [InlineData(" 9:30 PM ", 21, 30)]
    [InlineData("12 am", 0, 0)]
    [InlineData("12pm", 12, 0)]
    [InlineData("21:05", 21, 5)]
    [InlineData("7.45a.m.", 7, 45)]
    public void TryParseTime_ReadsWhatPeopleType(string text, int hour, int minute)
    {
        Assert.True(NoteReminder.TryParseTime(text, out var time));
        Assert.Equal(new TimeSpan(hour, minute, 0), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("13pm")]
    [InlineData("24:00")]
    [InlineData("9:60")]
    [InlineData("noon")]
    [InlineData("9:5")]
    public void TryParseTime_RefusesOtherText(string text) => Assert.False(NoteReminder.TryParseTime(text, out _));
}
