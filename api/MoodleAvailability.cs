using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace MoodleMigration.Api;

public sealed record MoodleAvailabilityContext(HashSet<long> GroupIds, HashSet<long> GroupingIds) {
    public HashSet<long> ActivityIds { get; init; } = [];
    public Dictionary<long, int> CompletionStates { get; init; } = [];
    public Dictionary<long, decimal> GradePercentages { get; init; } = [];
}

public static class MoodleAvailability {
    public static async Task<MoodleAvailabilityContext> LoadContextAsync(SqlConnection db, int courseId, int userId,
        CancellationToken ct) {
        var groups = new HashSet<long>();
        await using (var command = new SqlCommand("""
            SELECT g.source_group_id
            FROM dbo.lms_moodle_groups g
            JOIN dbo.lms_moodle_group_members gm
              ON gm.source_key = g.source_key AND gm.source_group_id = g.source_group_id
            WHERE g.course_id = @course AND gm.user_id = @user
            """, db)) {
            command.Parameters.AddWithValue("@course", courseId);
            command.Parameters.AddWithValue("@user", userId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) groups.Add(reader.GetInt64(0));
        }

        var groupings = new HashSet<long>();
        await using (var command = new SqlCommand("""
            SELECT DISTINCT gg.source_grouping_id
            FROM dbo.lms_moodle_groupings g
            JOIN dbo.lms_moodle_grouping_groups gg
              ON gg.source_key = g.source_key AND gg.source_grouping_id = g.source_grouping_id
            JOIN dbo.lms_moodle_group_members gm
              ON gm.source_key = gg.source_key AND gm.source_group_id = gg.source_group_id
            WHERE g.course_id = @course AND gm.user_id = @user
            """, db)) {
            command.Parameters.AddWithValue("@course", courseId);
            command.Parameters.AddWithValue("@user", userId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) groupings.Add(reader.GetInt64(0));
        }

        var completions = new Dictionary<long, int>();
        var activityIds = new HashSet<long>();
        await using (var command = new SqlCommand("""
            SELECT m.source_id
            FROM dbo.lms_moodle_import_map m
            JOIN dbo.lms_activities a ON a.id = m.target_id
            JOIN dbo.lms_sections s ON s.id = a.section_id
            WHERE s.course_id = @course AND m.entity_type = N'activity'
            """, db)) {
            command.Parameters.AddWithValue("@course", courseId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) activityIds.Add(reader.GetInt64(0));
        }
        await using (var command = new SqlCommand("""
            SELECT source_activity_id, completion_state
            FROM dbo.lms_moodle_completions
            WHERE course_id = @course AND user_id = @user AND source_activity_id > 0
            """, db)) {
            command.Parameters.AddWithValue("@course", courseId);
            command.Parameters.AddWithValue("@user", userId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) completions[reader.GetInt64(0)] = reader.GetByte(1);
        }

        var grades = new Dictionary<long, decimal>();
        await using (var command = new SqlCommand("""
            SELECT source_item_id, final_grade, raw_grade_min, raw_grade_max
            FROM dbo.lms_moodle_grades
            WHERE course_id = @course AND user_id = @user AND source_item_id IS NOT NULL
                AND final_grade IS NOT NULL AND raw_grade_max <> raw_grade_min
            """, db)) {
            command.Parameters.AddWithValue("@course", courseId);
            command.Parameters.AddWithValue("@user", userId);
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) {
                var score = (reader.GetDecimal(1) - reader.GetDecimal(2)) * 100m /
                    (reader.GetDecimal(3) - reader.GetDecimal(2));
                grades[reader.GetInt64(0)] = score;
            }
        }

        return new MoodleAvailabilityContext(groups, groupings) {
            ActivityIds = activityIds,
            CompletionStates = completions,
            GradePercentages = grades,
        };
    }

    public static bool IsAvailable(string? json, MoodleAvailabilityContext context, long? now = null) {
        if (string.IsNullOrWhiteSpace(json)) return true;
        try {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            return TryEvaluate(document.RootElement, context,
                now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 0, out var available) && available;
        }
        catch (JsonException) {
            return false;
        }
    }

    private static bool TryEvaluate(JsonElement node, MoodleAvailabilityContext context, long now, int depth,
        out bool available) {
        available = false;
        if (depth > 16 || node.ValueKind != JsonValueKind.Object) return false;
        if (node.TryGetProperty("op", out var operation)) {
            if (operation.ValueKind != JsonValueKind.String ||
                !node.TryGetProperty("c", out var children) || children.ValueKind != JsonValueKind.Array)
                return false;
            var results = new List<bool>();
            foreach (var child in children.EnumerateArray()) {
                if (!TryEvaluate(child, context, now, depth + 1, out var childAvailable)) return false;
                results.Add(childAvailable);
            }
            available = operation.GetString() switch {
                "&" => results.All(result => result),
                "|" => results.Any(result => result),
                "!&" => !results.All(result => result),
                "!|" => !results.Any(result => result),
                _ => false,
            };
            return operation.GetString() is "&" or "|" or "!&" or "!|";
        }

        if (!node.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
            return false;
        var typeName = type.GetString();
        if (typeName == "date" && node.TryGetProperty("t", out var time) &&
            time.TryGetInt64(out var timestamp) && node.TryGetProperty("d", out var direction) &&
            direction.ValueKind == JsonValueKind.String) {
            available = direction.GetString() switch {
                ">=" => now >= timestamp,
                "<" => now < timestamp,
                _ => false,
            };
            return direction.GetString() is ">=" or "<";
        }
        if (typeName == "group") {
            available = !node.TryGetProperty("id", out var groupId)
                ? context.GroupIds.Count > 0
                : groupId.TryGetInt64(out var id) &&
                    (id == 0 ? context.GroupIds.Count > 0 : context.GroupIds.Contains(id));
            return !node.TryGetProperty("id", out groupId) || groupId.TryGetInt64(out _);
        }
        if (typeName == "grouping" && node.TryGetProperty("id", out var groupingId)) {
            available = groupingId.TryGetInt64(out var grouping) && context.GroupingIds.Contains(grouping);
            return groupingId.TryGetInt64(out _);
        }
        if (typeName == "completion" && node.TryGetProperty("cm", out var activityId) &&
            activityId.TryGetInt64(out var sourceActivityId) &&
            node.TryGetProperty("e", out var expected) && expected.TryGetInt32(out var expectedState) &&
            expectedState is >= 0 and <= 3 && context.ActivityIds.Contains(sourceActivityId)) {
            var state = context.CompletionStates.GetValueOrDefault(sourceActivityId, 0);
            available = expectedState switch {
                0 => state is 0 or 3,
                1 => state is 1 or 2,
                _ => state == expectedState,
            };
            return true;
        }
        if (typeName == "grade" && node.TryGetProperty("id", out var itemId) &&
            itemId.TryGetInt64(out var sourceItemId)) {
            decimal? minimum = null;
            decimal? maximum = null;
            if (node.TryGetProperty("min", out var minElement)) {
                if (!minElement.TryGetDecimal(out var min)) return false;
                minimum = min;
            }
            if (node.TryGetProperty("max", out var maxElement)) {
                if (!maxElement.TryGetDecimal(out var max)) return false;
                maximum = max;
            }
            available = context.GradePercentages.TryGetValue(sourceItemId, out var score) &&
                (minimum is null || score >= minimum.Value) &&
                (maximum is null || score < maximum.Value);
            return true;
        }

        return false;
    }
}
