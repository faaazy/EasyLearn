using EasyLearn.Api.Reviews;

namespace EasyLearn.Tests;

public sealed class SchedulerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 31, 23, 58, 0, TimeSpan.FromHours(-4));

    [Theory]
    [InlineData(1, 60)]
    [InlineData(2, 330)]
    [InlineData(3, 600)]
    [InlineData(4, 691200)]
    public void FirstIntervalUsesClockAndUtc(int rating, int seconds)
    {
        var next = new ReviewScheduler().Schedule(null, rating, Start);
        Assert.Equal(Start.AddSeconds(seconds), next.DueAt);
        Assert.Equal(TimeSpan.Zero, next.DueAt.Offset);
        Assert.Contains("FSRS-6", next.Algorithm);
    }

    [Fact]
    public void RestoredLearningStepGraduatesAndLapseStartsRelearning()
    {
        var initial = new ReviewScheduler().Schedule(null, 3, Start);
        var graduated = new ReviewScheduler().Schedule(initial.StateJson, 3, initial.DueAt);
        Assert.True(graduated.DueAt >= initial.DueAt.AddDays(1));
        var lapse = new ReviewScheduler().Schedule(graduated.StateJson, 1, graduated.DueAt);
        Assert.Equal(graduated.DueAt.AddMinutes(10), lapse.DueAt);
        Assert.Equal(lapse, new ReviewScheduler().Schedule(graduated.StateJson, 1, graduated.DueAt));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void InvalidRatingIsRejected(int rating) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ReviewScheduler().Schedule(null, rating, Start));
}
