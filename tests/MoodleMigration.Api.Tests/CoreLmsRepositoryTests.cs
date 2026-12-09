using Microsoft.Extensions.Configuration;

namespace MoodleMigration.Api.Tests;

public class CoreLmsRepositoryTests {
    private readonly CoreLmsRepository repository = new(new ConfigurationBuilder().Build());

    [Fact]
    public async Task CreateSectionRejectsInvalidSectionNumber() {
        await Assert.ThrowsAsync<ArgumentException>(() => repository.CreateSectionAsync(1,
            new SectionRequest(-1, "Week 1", ""), new LmsUser(2, "teacher@example.com", "Teacher", "teacher"),
            CancellationToken.None));
    }

    [Fact]
    public async Task CreateActivityRejectsUnsupportedType() {
        await Assert.ThrowsAsync<ArgumentException>(() => repository.CreateActivityAsync(1,
            new ActivityRequest("file", "Document", "", null), new LmsUser(2, "teacher@example.com", "Teacher", "teacher"),
            CancellationToken.None));
    }

    [Theory]
    [InlineData("quiz")]
    [InlineData("forum")]
    [InlineData("choice")]
    [InlineData("glossary")]
    public async Task CreateActivityAcceptsInteractiveCoreTypes(string type) {
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.CreateActivityAsync(1,
            new ActivityRequest(type, "Activity", "", null),
            new LmsUser(2, "teacher@example.com", "Teacher", "teacher"), CancellationToken.None));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///C:/private.txt")]
    [InlineData("/relative/path")]
    public async Task CreateUrlActivityRejectsNonHttpAddresses(string url) {
        await Assert.ThrowsAsync<ArgumentException>(() => repository.CreateActivityAsync(1,
            new ActivityRequest("url", "External resource", "", url),
            new LmsUser(2, "teacher@example.com", "Teacher", "teacher"), CancellationToken.None));
    }
}
