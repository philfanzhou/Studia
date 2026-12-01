using Ruoyu.Study.Common.Learning;
using Xunit;

namespace Ruoyu.Study.Student.Domain.Tests;

public sealed class LearningDayTests
{
    [Theory]
    [InlineData("2026-10-27T15:59:59Z", "2026-10-27")]
    [InlineData("2026-10-27T16:00:00Z", "2026-10-28")]
    [InlineData("2026-10-28T00:00:00+14:00", "2026-10-27")]
    public void BeijingDateUsesTheServerInstant(string instant, string expected) =>
        Assert.Equal(expected, LearningDay.From(DateTimeOffset.Parse(instant)).ToString("yyyy-MM-dd"));
}
