namespace MoodleMigration.Api.Tests;

public class MoodleAvailabilityTests {
    private static readonly MoodleAvailabilityContext MemberContext = new(
        new HashSet<long> { 7 }, new HashSet<long> { 12 }) {
        ActivityIds = new HashSet<long> { 101, 102 },
        CompletionStates = new Dictionary<long, int> { [101] = 2 },
        GradePercentages = new Dictionary<long, decimal> { [22] = 75m },
    };

    [Fact]
    public void IsAvailableEvaluatesDateGroupAndGroupingConditions() {
        const string conditions = """
            {"op":"&","showc":[false,true,true],"c":[
              {"type":"date","d":">=","t":100},
              {"type":"group","id":7},
              {"type":"grouping","id":12}
            ]}
            """;

        Assert.True(MoodleAvailability.IsAvailable(conditions, MemberContext, 100));
        Assert.False(MoodleAvailability.IsAvailable(conditions, MemberContext, 99));
        Assert.True(MoodleAvailability.IsAvailable(
            """{"op":"&","c":[{"type":"group","id":0}]}""", MemberContext));
    }

    [Fact]
    public void IsAvailableEvaluatesOrAndNegatedOperators() {
        const string conditions = """
            {"op":"|","show":true,"c":[
              {"op":"!&","c":[{"type":"group","id":99}]},
              {"type":"date","d":"<","t":200}
            ]}
            """;

        Assert.True(MoodleAvailability.IsAvailable(conditions, MemberContext, 250));
        Assert.False(MoodleAvailability.IsAvailable(
            """{"op":"&","c":[{"type":"group","id":7},{"type":"date","d":"<","t":200}]}""",
            MemberContext, 250));
    }

    [Fact]
    public void IsAvailableEvaluatesImportedCompletionAndNormalizedGradeConditions() {
        Assert.True(MoodleAvailability.IsAvailable(
            """{"op":"&","c":[{"type":"completion","cm":101,"e":1},{"type":"grade","id":22,"min":75,"max":100}]}""",
            MemberContext));
        Assert.False(MoodleAvailability.IsAvailable(
            """{"op":"&","c":[{"type":"completion","cm":101,"e":3}]}""", MemberContext));
        Assert.True(MoodleAvailability.IsAvailable(
            """{"op":"&","c":[{"type":"completion","cm":102,"e":0}]}""", MemberContext));
        Assert.False(MoodleAvailability.IsAvailable(
            """{"op":"&","c":[{"type":"grade","id":22,"min":75.01}]}""", MemberContext));
    }

    [Fact]
    public void IsAvailableAllowsEmptyConditionsAndFailsClosedForUnsupportedOrMalformedConditions() {
        Assert.True(MoodleAvailability.IsAvailable(null, MemberContext));
        Assert.False(MoodleAvailability.IsAvailable(
            """{"op":"&","c":[{"type":"profile","field":"department","op":"is","value":"Math"}]}""",
            MemberContext));
        Assert.False(MoodleAvailability.IsAvailable("{invalid", MemberContext));
    }
}
