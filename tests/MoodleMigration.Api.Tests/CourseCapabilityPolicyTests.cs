using MoodleMigration.Api;

namespace MoodleMigration.Api.Tests;

public class CourseCapabilityPolicyTests {
    [Fact]
    public void AdministratorCanManageCourse() {
        var capabilities = CourseCapabilityPolicy.For("admin", null, false);
        Assert.True(capabilities.CanManageContent);
        Assert.True(capabilities.CanGrade);
        Assert.True(capabilities.CanManageEnrolments);
        Assert.False(capabilities.CanSubmit);
    }

    [Fact]
    public void StudentCannotGainTeacherCapabilitiesFromMismatchedEnrolment() {
        var capabilities = CourseCapabilityPolicy.For("student", "teacher", false);
        Assert.False(capabilities.CanManageContent);
        Assert.False(capabilities.CanGrade);
    }

    [Fact]
    public void UnenrolledStudentCanOnlySelfEnrolWhenEnabled() {
        var capabilities = CourseCapabilityPolicy.For("student", null, true);
        Assert.True(capabilities.CanSelfEnrol);
        Assert.False(capabilities.CanView);
        Assert.False(capabilities.CanSubmit);
    }

    [Fact]
    public void EnrolledStudentCanViewAndSubmit() {
        var capabilities = CourseCapabilityPolicy.For("student", "student", true);
        Assert.True(capabilities.CanView);
        Assert.True(capabilities.CanSubmit);
        Assert.False(capabilities.CanManageEnrolments);
        Assert.False(capabilities.CanSelfEnrol);
    }
}
