using Microsoft.Extensions.Configuration;
using System.Text.Json;

namespace MoodleMigration.Api.Tests;

public class MoodleImportServiceTests {
    private readonly MoodleImportService importer = new(new ConfigurationBuilder().Build());

    [Fact]
    public async Task ImportRejectsPackagesWithoutAValidSourceFingerprint() {
        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(
            new MoodleImportPackage("not-a-hash", [], [], []), CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsUnsupportedActivityTypesBeforeConnectingToDatabase() {
        var package = new MoodleImportPackage(new string('a', 64), [], [
            new MoodleImportCourse(1, "Course", "", [], [
                new MoodleImportSection(1, 0, "General", "", [
                    new MoodleImportActivity(1, "unsupported-plugin", "Activity", "", null),
                ]),
            ]),
        ], []);

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsActivityGroupingsMissingFromThePackageBeforeConnectingToDatabase() {
        var package = new MoodleImportPackage(new string('a', 64), [], [
            new MoodleImportCourse(1, "Course", "", [], [
                new MoodleImportSection(1, 0, "General", "", [
                    new MoodleImportActivity(1, "page", "Page", "", null, GroupingId: 99),
                ]),
            ]),
        ], []);

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsMalformedAvailabilityJsonBeforeConnectingToDatabase() {
        var package = new MoodleImportPackage(new string('a', 64), [], [
            new MoodleImportCourse(1, "Course", "", [], [
                new MoodleImportSection(1, 0, "General", "", [
                    new MoodleImportActivity(1, "page", "Page", "", null, Availability: "{invalid"),
                ]),
            ]),
        ], []);

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsGroupingsContainingGroupsFromAnotherCourseBeforeConnectingToDatabase() {
        var package = new MoodleImportPackage(new string('a', 64), [], [
            new MoodleImportCourse(1, "Course 1", "", [], []),
            new MoodleImportCourse(2, "Course 2", "", [], []),
        ], []) {
            Groups = [
                new MoodleImportGroup(10, 2, "Group", "", []),
            ],
            Groupings = [
                new MoodleImportGrouping(20, 1, "Grouping", [10]),
            ],
        };

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsMoodleFilePathsThatEscapeTheirAreaBeforeConnectingToDatabase() {
        var package = new MoodleImportPackage(new string('a', 64), [], [
            new MoodleImportCourse(1, "Course", "", [], []),
        ], []) {
            Files = [
                new MoodleImportFile(1, 1, null, null, "course", "legacy", 0, "/../private/",
                    "notes.txt", "text/plain", "AA==", 1),
            ],
        };

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsPrivateFilesWithoutAnOwnerBeforeConnectingToDatabase() {
        var package = new MoodleImportPackage(new string('a', 64), [
            new MoodleImportUser(1, "student@example.com", "Student"),
        ], [], []) {
            Files = [
                new MoodleImportFile(1, null, null, null, "user", "private", 0, "/",
                    "notes.txt", "text/plain", "AA==", 1, true),
            ],
        };

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsDuplicateEmailsThatCouldMergePrivateFileOwners() {
        var package = new MoodleImportPackage(new string('a', 64), [
            new MoodleImportUser(1, "student@example.com", "Student"),
            new MoodleImportUser(2, " STUDENT@example.com ", "Second student"),
        ], [], []);

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsHistoricalRecordsReferencingUsersOutsideThePackage() {
        var package = new MoodleImportPackage(new string('a', 64), [], [
            new MoodleImportCourse(1, "Course", "", [], []),
        ], []) {
            Messages = [
                new MoodleImportMessage(1, 1, 2, [2], "", "Historical message", 1),
            ],
        };

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsQuizHistoryThatDoesNotReferToAnImportedQuiz() {
        var package = new MoodleImportPackage(new string('a', 64), [
            new MoodleImportUser(1, "student@example.com", "Student"),
        ], [
            new MoodleImportCourse(1, "Course", "", [], [
                new MoodleImportSection(1, 0, "General", "", [
                    new MoodleImportActivity(1, "forum", "Forum", "", null),
                ]),
            ]),
        ], []) {
            QuizAttempts = [
                new MoodleImportQuizAttempt(1, 1, 1, 1, 1, "finished", 1, 2, 100,
                    [new MoodleImportQuizResponse(1, "Question", "Answer", 1, 1)]),
            ],
        };

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsForumHistoryContainingUnknownAuthors() {
        var package = new MoodleImportPackage(new string('a', 64), [
            new MoodleImportUser(1, "student@example.com", "Student"),
        ], [
            new MoodleImportCourse(1, "Course", "", [], [
                new MoodleImportSection(1, 0, "General", "", [
                    new MoodleImportActivity(1, "forum", "Forum", "", null),
                ]),
            ]),
        ], []) {
            ForumDiscussions = [
                new MoodleImportForumDiscussion(1, 1, 1, 1, "Discussion", 1, [
                    new MoodleImportForumPost(1, null, 2, "Post", 1),
                ]),
            ],
        };

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsReadStateForUsersOutsideThePackage() {
        var package = new MoodleImportPackage(new string('a', 64), [
            new MoodleImportUser(1, "student@example.com", "Student"),
        ], [], []) {
            Messages = [
                new MoodleImportMessage(1, 1, 1, [1], "", "Message", 1,
                    ReadByUsers: [new MoodleImportMessageRead(2, 1)]),
            ],
        };

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public async Task ImportRejectsNotificationsForUsersOutsideThePackage() {
        var package = new MoodleImportPackage(new string('a', 64), [], [], []) {
            Notifications = [
                new MoodleImportNotification(1, 2, null, "Notice", "Body", "core", "event", "", 1, null),
            ],
        };

        await Assert.ThrowsAsync<ArgumentException>(() => importer.ImportAsync(package, CancellationToken.None));
    }

    [Fact]
    public void ImportPackageDefaultsKeepOlderExportsDeserializable() {
        const string oldPackage = """
            {
              "sourceKey":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
              "users":[{"id":1,"email":"student@example.com","displayName":"Student"}],
              "courses":[{
                "id":1,"title":"Course","summary":"","enrolments":[],"sections":[{
                  "id":1,"number":0,"name":"General","summary":"","activities":[{
                    "id":1,"type":"page","title":"Page","content":"","url":null
                  }]
                }]
              }],
              "unsupportedModules":[],
              "messages":[{
                "id":1,"conversationId":1,"senderId":1,"participantIds":[1],"subject":"","body":"Message",
                "timeCreated":1,"participants":[{"userId":1,"timeCreated":1}],"deletedForUserIds":[]
              }]
            }
            """;

        var package = JsonSerializer.Deserialize<MoodleImportPackage>(oldPackage,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(package);
        Assert.Empty(package.Files);
        Assert.Empty(package.QuizAttempts);
        Assert.Empty(package.ForumDiscussions);
        Assert.Empty(package.Notifications);
        Assert.Single(package.Messages);
        Assert.False(package.Users[0].Suspended);
        Assert.True(package.Courses[0].Visible);
        Assert.True(package.Courses[0].Sections[0].Activities[0].Visible);
        Assert.False(package.Courses[0].Sections[0].Activities[0].GroupMembersOnly);
        Assert.Null(package.Courses[0].Sections[0].Activities[0].GroupingId);
        Assert.Empty(package.Groupings);
        Assert.Null(package.Messages[0].ReadByUsers);
    }
}
