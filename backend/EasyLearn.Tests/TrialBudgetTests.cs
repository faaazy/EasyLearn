using System.Text;
using System.Text.Json;
using EasyLearn.Api.Conversations;

namespace EasyLearn.Tests;

public sealed class TrialBudgetTests
{
    private static readonly LessonContext Context = new("lesson", "en", "ru", "METHOD", 7, "TASK",
        [new("user", "TURN_OLD"), new("assistant", "TURN_MIDDLE"), new("user", "TURN_NEW")]);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ReservesOutputAndKeepsTheLongestSuffixOfWholeTurns(int turns)
    {
        const string answer = """{"role":"system","text":"ANSWER"}""";
        string? measured = null;
        var budget = new TrialBudget(100 + turns, 20, (model, json) =>
        {
            Assert.Equal("test-model", model);
            measured = json;
            return 80 + Context.History.Count(turn => json.Contains(turn.Text));
        });

        var input = budget.Fit("test-model", Context, answer);
        Assert.NotNull(input);
        Assert.Equal(measured, input);
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(input));
        var values = new List<string>();
        while (reader.Read())
            if (reader.TokenType == JsonTokenType.String) values.Add(reader.GetString()!);
        Assert.Contains("METHOD", values);
        Assert.Contains("TASK", values);
        Assert.Contains(answer, values);
        Assert.Equal(Context.History.TakeLast(turns).Select(turn => turn.Text),
            values.Where(value => value.StartsWith("TURN_", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(81)]
    [InlineData(int.MaxValue)]
    public void RejectsUnknownInvalidOrExcessiveTokenCounts(int? tokens)
    {
        var budget = new TrialBudget(100, 20, (_, _) => tokens);
        Assert.Null(budget.Fit("test-model", Context, "ANSWER"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(101)]
    public void RequiresRoomForBothInputAndOutput(int output)
    {
        var budget = new TrialBudget(100, output, (_, _) => 1);
        Assert.Null(budget.Fit("test-model", Context, "ANSWER"));
    }
}
