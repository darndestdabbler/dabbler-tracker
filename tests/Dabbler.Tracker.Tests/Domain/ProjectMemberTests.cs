using Dabbler.Tracker.Domain.Projects;
using Xunit;
using static Dabbler.Tracker.Domain.Projects.ProjectRole;

namespace Dabbler.Tracker.Tests.Domain;

public sealed class ProjectMemberTests
{
    private static ProjectMember Member(params ProjectRole[] roles) => new() { Roles = [.. roles] };

    [Fact]
    public void DevelopersServeAsPm_OnlyWhileTheProjectHasNoPm()
    {
        Assert.True(ProjectMember.DevelopersServeAsPm([Member(Developer)]));
        Assert.True(ProjectMember.DevelopersServeAsPm([Member(BA), Member(Developer)]));
        Assert.False(ProjectMember.DevelopersServeAsPm([Member(Developer), Member(BA, PM)]));
    }

    [Fact]
    public void ActingRoles_WithoutAPm_MakeEachDeveloperAPm_AndNobodyElse()
    {
        ProjectMember[] members = [Member(Developer), Member(EndUser, Developer), Member(BA), Member(EndUser)];

        Assert.Equal(
            [[PM, Developer], [PM, EndUser, Developer], [BA], [EndUser]],
            members.Select(m => m.ActingRoles(members)));
        Assert.Equal([Developer], members[0].Roles);
    }

    [Fact]
    public void ActingRoles_WithAPm_AreTheMembersOwn()
    {
        ProjectMember[] members = [Member(Developer), Member(PM, Developer), Member(BA)];

        Assert.All(members, m => Assert.Equal(m.Roles, m.ActingRoles(members)));
    }
}
