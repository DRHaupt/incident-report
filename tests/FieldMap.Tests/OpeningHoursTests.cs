using FieldMap.Core.Data;

namespace FieldMap.Tests;

public class OpeningHoursTests
{
    // Monday 2026-12-28, Saturday 2027-01-02, Sunday 2027-01-03.
    private static DateTime Mon(int h, int m = 0) => new(2026, 12, 28, h, m, 0);
    private static DateTime Sat(int h, int m = 0) => new(2027, 1, 2, h, m, 0);
    private static DateTime Sun(int h, int m = 0) => new(2027, 1, 3, h, m, 0);

    [Theory]
    [InlineData("24/7")]
    [InlineData("24 hours")]
    [InlineData("Open 24 hours, 7 days a week")]
    [InlineData("Mo-Su 00:00-24:00")]
    [InlineData("always open")]
    public void Always_open(string text)
    {
        var h = OpeningHours.Parse(text)!;
        Assert.True(h.Always);
        Assert.True(h.IsOpen(Sun(3)));
        Assert.Equal("Open 24/7", h.Describe(Sun(3)));
    }

    [Theory]
    [InlineData("Mo-Fr 08:00-17:00")]
    [InlineData("Mon-Fri 8am-5pm")]
    [InlineData("Monday to Friday 8:00 am - 5:00 pm")]
    [InlineData("M-F 8-5")]
    [InlineData("Weekdays 8-5")]
    [InlineData("Mo-Fr 08:00-17:00; PH off")]
    public void Office_hours(string text)
    {
        var h = OpeningHours.Parse(text)!;
        Assert.NotNull(h);
        Assert.False(h.Always);
        Assert.True(h.IsOpen(Mon(9)));
        Assert.False(h.IsOpen(Mon(7, 59)));
        Assert.False(h.IsOpen(Mon(17)));
        Assert.False(h.IsOpen(Sat(12)));
        Assert.Equal("Open now · closes 17:00", h.Describe(Mon(9)));
        Assert.Equal("Open now · closes in 30 min", h.Describe(Mon(16, 30)));
        Assert.Equal("Closed now · opens Mon 08:00", h.Describe(Sat(12)));
        Assert.Equal("Closed now · opens tomorrow 08:00", h.Describe(Sun(20)));
    }

    [Fact]
    public void Several_rules_and_later_rules_win()
    {
        var h = OpeningHours.Parse("Mon-Fri 6am-10pm, Sat 10-2, Sun closed")!;
        Assert.True(h.IsOpen(Sat(13)));
        Assert.False(h.IsOpen(Sat(14, 30)));
        Assert.False(h.IsOpen(Sun(12)));
        var o = OpeningHours.Parse("Mo-Su 08:00-20:00; Su off")!;
        Assert.True(o.IsOpen(Sat(19)));
        Assert.False(o.IsOpen(Sun(12)));
        var split = OpeningHours.Parse("Mo-Fr 08:00-12:00,13:00-17:00")!;
        Assert.False(split.IsOpen(Mon(12, 30)));
        Assert.True(split.IsOpen(Mon(13, 30)));
    }

    [Fact]
    public void Past_midnight_and_over_the_weekend()
    {
        var bar = OpeningHours.Parse("Fr-Sa 18:00-02:00")!;
        Assert.True(bar.IsOpen(Sat(1)));   // Friday night
        Assert.True(bar.IsOpen(Sun(1)));   // Saturday night
        Assert.False(bar.IsOpen(Mon(1)));
        var sunday = OpeningHours.Parse("Su 20:00-04:00")!;
        Assert.True(sunday.IsOpen(Mon(3))); // runs over into Monday
        Assert.Equal("Open now · closes in 60 min", sunday.Describe(Mon(3)));
    }

    [Theory]
    [InlineData("During school hours")]
    [InlineData("Mo-Fr 08:00-16:00 (school days only)")]
    [InlineData("Jan-Mar Mo-Fr 08:00-17:00")]
    [InlineData("yes")]
    [InlineData("public")]
    [InlineData("Inside the main entrance")]
    [InlineData("")]
    public void Text_it_does_not_understand_is_not_guessed(string text) => Assert.Null(OpeningHours.Parse(text));

    [Fact]
    public void An_AED_list_access_column_is_used_when_it_reads_as_hours()
    {
        Assert.True(OpeningHours.ForPlace(new Dictionary<string, string> { ["access"] = "24/7" })!.Always);
        Assert.Null(OpeningHours.ForPlace(new Dictionary<string, string> { ["access"] = "yes" }));
        Assert.Equal("Mo-Fr 08:00-16:00", OpeningHours.ForPlace(new Dictionary<string, string> { ["access"] = "yes", ["opening_hours"] = "Mo-Fr 08:00-16:00" })!.Text);
    }
}
