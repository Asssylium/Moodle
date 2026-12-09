using Microsoft.Extensions.Configuration;

namespace MoodleMigration.Api.Tests;

public class LmsLearningRepositoryTests {
    private readonly LmsLearningRepository repository = new(new ConfigurationBuilder().Build());
    private readonly LmsUser user = new(7, "student@example.com", "Student", "student");

    [Fact]
    public async Task AssignmentSubmissionRejectsBlankContent() {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            repository.SubmitAssignmentAsync(1, user, "  ", CancellationToken.None));
    }

    [Fact]
    public async Task GradingRejectsValuesOutsideTheScale() {
        await Assert.ThrowsAsync<ArgumentException>(() => repository.GradeAssignmentAsync(1,
            new GradeRequest(8, 100.01m, ""), user, CancellationToken.None));
    }

    [Fact]
    public async Task MessagingRejectsSelfMessages() {
        await Assert.ThrowsAsync<ArgumentException>(() => repository.SendMessageAsync(2, user,
            new MessageRequest(user.Id, "Not allowed"), CancellationToken.None));
    }

    [Fact]
    public async Task MarkingImportedMessageReadRejectsInvalidSourceKeyBeforeOpeningDatabase() {
        await Assert.ThrowsAsync<ArgumentException>(() => repository.MarkMoodleMessageReadAsync(
            "invalid", 1, user, CancellationToken.None));
    }

    [Fact]
    public async Task FileUploadRejectsFilesOverTheSizeLimitBeforeOpeningDatabase() {
        await Assert.ThrowsAsync<ArgumentException>(() => repository.SaveFileAsync(2, user, "large.bin",
            "application/octet-stream", new byte[10 * 1024 * 1024 + 1], CancellationToken.None));
    }
}
