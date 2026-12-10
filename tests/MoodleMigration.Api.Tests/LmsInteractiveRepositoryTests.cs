namespace MoodleMigration.Api.Tests;

public class LmsInteractiveRepositoryTests {
    [Fact]
    public void QuestionValidationRejectsDuplicateOrOutOfRangeCorrectOptions() {
        Assert.Throws<ArgumentException>(() => LmsInteractiveRepository.ValidateQuestion(
            new QuizQuestionRequest("single_choice", "Choose one", ["A", "B"], [0, 0], null, 1)));
        Assert.Throws<ArgumentException>(() => LmsInteractiveRepository.ValidateQuestion(
            new QuizQuestionRequest("multiple_choice", "Choose all", ["A", "B"], [2], null, 1)));
    }

    [Fact]
    public void QuestionValidationRequiresAnswerKeyForShortAnswer() {
        Assert.Throws<ArgumentException>(() => LmsInteractiveRepository.ValidateQuestion(
            new QuizQuestionRequest("short_answer", "Answer this", [], [], "", 1)));
    }

    [Fact]
    public void QuizGradingUsesQuestionWeightsAndCaseInsensitiveShortAnswers() {
        var questions = new QuizQuestionView[] {
            new(1, "single_choice", "Pick one", ["A", "B"], [1], null, 2),
            new(2, "short_answer", "Say hello", [], [], "Hello", 1),
        };
        var answers = new QuizAnswer[] {
            new(1, [1], null),
            new(2, [], " hELLo "),
        };

        Assert.Equal(100m, LmsInteractiveRepository.CalculateGrade(questions, answers));
        Assert.Equal(66.67m, LmsInteractiveRepository.CalculateGrade(questions,
            [new QuizAnswer(1, [1], null)]));
    }

    [Fact]
    public void AnswerValidationRejectsDuplicateQuestionIDs() {
        Assert.Throws<ArgumentException>(() => LmsInteractiveRepository.ValidateAnswers(
            new QuizSubmitRequest([
                new QuizAnswer(1, [0], null),
                new QuizAnswer(1, [1], null),
            ])));
    }

    [Fact]
    public void ForumValidationRejectsBlankPostsAndInvalidParentIDs() {
        Assert.Throws<ArgumentException>(() =>
            LmsInteractiveRepository.ValidateDiscussion(new ForumDiscussionRequest("Title", " ")));
        Assert.Throws<ArgumentException>(() =>
            LmsInteractiveRepository.ValidatePost(new ForumPostRequest("Reply", 0)));
    }

    [Fact]
    public void ChoiceValidationRejectsDuplicateOptions() {
        Assert.Throws<ArgumentException>(() => LmsInteractiveRepository.ValidateChoiceOptions(
            new ChoiceOptionsRequest(["Yes", " yes "])));
    }

    [Fact]
    public void ChoiceSettingsRejectImpossibleSelectionLimitsAndTimeWindows() {
        Assert.Throws<ArgumentException>(() => LmsInteractiveRepository.ValidateChoiceSettings(
            new ChoiceSettingsRequest(null, null, false, 2)));
        Assert.Throws<ArgumentException>(() => LmsInteractiveRepository.ValidateChoiceSettings(
            new ChoiceSettingsRequest(DateTime.UtcNow.AddHours(2), DateTime.UtcNow.AddHours(1), true, 2)));
        LmsInteractiveRepository.ValidateChoiceSettings(new ChoiceSettingsRequest(
            DateTime.UtcNow, DateTime.UtcNow.AddHours(1), true, 3));
    }

    [Fact]
    public void GlossaryValidationRejectsBlankTerms() {
        Assert.Throws<ArgumentException>(() => LmsInteractiveRepository.ValidateGlossaryEntry(
            new GlossaryEntryRequest(" ", "Definition")));
    }

    [Fact]
    public void GlossaryValidationRequiresUniqueBoundedAliases() {
        Assert.Throws<ArgumentException>(() => LmsInteractiveRepository.ValidateGlossaryEntry(
            new GlossaryEntryRequest("Term", "Definition", ["alias", " ALIAS "])));
        LmsInteractiveRepository.ValidateGlossaryEntry(new GlossaryEntryRequest(
            "Term", "Definition", ["short name", "alternate"]));
    }
}
