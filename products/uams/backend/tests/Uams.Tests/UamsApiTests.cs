using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Uams.Host.Data;
using Xunit;
using static Uams.Tests.TestApiHelpers;

namespace Uams.Tests;

public sealed class UamsApiTests(UamsApiFixture fixture) : IClassFixture<UamsApiFixture>
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Auth_Menu_And_Unauthorized_ProblemDetails()
    {
        var anonymous = fixture.NewSession();
        var response = await anonymous.SendRawAsync(HttpMethod.Get, "/api/v1/users");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("code").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));

        var admin = await fixture.AdminSessionAsync();
        var me = await admin.GetJsonAsync("/api/v1/me");
        Assert.Equal("admin", me.Json.GetProperty("username").GetString());
        Assert.True(me.Json.GetProperty("isSuperAdmin").GetBoolean());
        var menu = await admin.GetJsonAsync("/api/v1/me/menu");
        var codes = menu.Json.GetProperty("visibleActivities").EnumerateArray().Select(a => a.GetProperty("code").GetString()).ToList();
        Assert.Contains("Settings", codes);
        Assert.Contains("Users", codes);
        Assert.DoesNotContain("Login", codes);
        Assert.True(menu.Json.GetProperty("accessVersion").GetInt64() >= 1);
    }

    [Fact]
    public async Task ActivityTree_Validation_And_NonSuperAdminCannotMutate()
    {
        var admin = await fixture.AdminSessionAsync();
        var demo = await admin.CreateSubsystemAsync();
        var rootId = demo.GetProperty("id").GetGuid();
        var subsystemId = demo.GetProperty("subsystemId").GetGuid();
        var code = demo.GetProperty("code").GetString()!;

        var duplicate = await admin.PostJsonAsync("/api/v1/activities", new { parentId = (Guid?)null, code, title = "تکراری", category = (string?)null, isEnabled = true, requiresEditor = false });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var invalid = await admin.PostJsonAsync("/api/v1/activities", new { parentId = (Guid?)null, code = "bad code!", title = "نامعتبر", category = (string?)null, isEnabled = true, requiresEditor = false });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var childId = await admin.CreateChildAsync(rootId, "ChildA", "فرزند اول");
        var duplicateChild = await admin.PostJsonAsync("/api/v1/activities", new { parentId = rootId, code = "childa", title = "تکراری", category = (string?)null, isEnabled = true, requiresEditor = false });
        Assert.Equal(HttpStatusCode.Conflict, duplicateChild.StatusCode);

        var newTitle = "عنوان تازه " + code;
        var updated = await admin.PutJsonAsync($"/api/v1/activities/{rootId}", new { title = newTitle, category = "آزمون", isEnabled = true, requiresEditor = true, isRegional = false, metadataJson = (string?)null });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var tree = await admin.GetJsonAsync("/api/v1/activities/tree");
        var rootRow = tree.Json.GetProperty("activities").EnumerateArray().First(a => a.GetProperty("id").GetGuid() == rootId);
        Assert.Equal(newTitle, rootRow.GetProperty("title").GetString());
        Assert.Equal(newTitle, rootRow.GetProperty("subsystemTitle").GetString());
        Assert.True(rootRow.GetProperty("requiresEditor").GetBoolean());

        var username = UamsApiFixture.Unique("tree");
        var user = await admin.CreateUserAsync(subsystemId, username);
        var userId = user.GetProperty("id").GetGuid();
        var deniedLogin = await fixture.NewSession().LoginAsync(username, "Passw0rd!", code);
        Assert.Equal(403, deniedLogin.StatusCodeInt);
        Assert.Equal("no_panel_access", deniedLogin.Json.GetProperty("code").GetString());
        Assert.True(deniedLogin.Json.GetProperty("accessDenied").GetBoolean());
        Assert.Equal("شما دسترسی لازم را ندارید. لطفاً با مدیریت سایت تماس بگیرید.", deniedLogin.Json.GetProperty("message").GetString());

        var grant = await admin.PostJsonAsync($"/api/v1/activities/{rootId}/users/grant", new { userIds = new[] { userId }, includeDescendants = true });
        Assert.Equal(HttpStatusCode.OK, grant.StatusCode);
        var userSession = fixture.NewSession();
        var login = await userSession.LoginAsync(username, "Passw0rd!", code);
        Assert.Equal(200, login.StatusCodeInt);
        var userTry = await userSession.PostJsonAsync("/api/v1/activities", new { parentId = rootId, code = "Forbidden", title = "ممنوع", category = (string?)null, isEnabled = true, requiresEditor = false });
        Assert.Equal(HttpStatusCode.Forbidden, userTry.StatusCode);

        var deleteRoot = await admin.DeleteJsonAsync($"/api/v1/activities/{rootId}");
        Assert.Equal(HttpStatusCode.Conflict, deleteRoot.StatusCode);
        var deleteChild = await admin.DeleteJsonAsync($"/api/v1/activities/{childId}");
        Assert.Equal(HttpStatusCode.NoContent, deleteChild.StatusCode);
    }

    [Fact]
    public async Task EffectivePermissions_DenyPrecedence_Regrant_GroupDeny_AndRoleRemoval()
    {
        var admin = await fixture.AdminSessionAsync();
        var demo = await admin.CreateSubsystemAsync();
        var rootId = demo.GetProperty("id").GetGuid(); var subsystemId = demo.GetProperty("subsystemId").GetGuid(); var rootCode = demo.GetProperty("code").GetString()!;
        var leaveId = await admin.CreateChildAsync(rootId, "Leave", "مرخصی");
        var requestId = await admin.CreateChildAsync(leaveId, "Request", "ثبت درخواست");
        var approveId = await admin.CreateChildAsync(leaveId, "Approve", "تأیید درخواست");
        var username = UamsApiFixture.Unique("perm");
        var user = await admin.CreateUserAsync(subsystemId, username);
        var userId = user.GetProperty("id").GetGuid();
        var suffix = UamsApiFixture.Unique("x");
        var g1 = await admin.CreateGroupAsync(subsystemId, "گروه یک " + suffix, "G1" + suffix);
        var g2 = await admin.CreateGroupAsync(subsystemId, "گروه دو " + suffix, "G2" + suffix);
        var r1 = await admin.CreateRoleAsync(subsystemId, "نقش مرخصی " + suffix, "R1" + suffix);
        var r2 = await admin.CreateRoleAsync(subsystemId, "نقش تأیید " + suffix, "R2" + suffix);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/groups/{g1}/members", new { userId })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/groups/{g2}/members", new { userId })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/groups/{g1}/roles", new { roleId = r1 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/groups/{g2}/roles", new { roleId = r2 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{leaveId}/roles", new { roleId = r1 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{approveId}/roles", new { roleId = r2 })).StatusCode);

        var codes = new[] { "Leave", "Request", "Approve" };
        var results = await admin.CheckUsersAsync([userId], codes, subsystemId);
        Assert.True(PermissionFor(results, userId, "Leave"));
        Assert.True(PermissionFor(results, userId, "Request"));
        Assert.True(PermissionFor(results, userId, "Approve"));

        // Direct deny at Approve overrides the role grant and does not affect the sibling Request.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{approveId}/users/revoke", new { userIds = new[] { userId } })).StatusCode);
        results = await admin.CheckUsersAsync([userId], codes, subsystemId);
        Assert.True(PermissionFor(results, userId, "Request"));
        Assert.False(PermissionFor(results, userId, "Approve"));
        var approveRow = results.EnumerateArray().First(r => r.GetProperty("activity").GetString() == "Approve");
        Assert.True(approveRow.GetProperty("isDenied").GetBoolean());

        // Re-granting the same user+activity removes only that allocation's deny.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{approveId}/users/grant", new { userIds = new[] { userId }, includeDescendants = false })).StatusCode);
        results = await admin.CheckUsersAsync([userId], codes, subsystemId);
        Assert.True(PermissionFor(results, userId, "Approve"));

        // A group deny at an ancestor overrides direct, other-group and role grants on descendants.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{leaveId}/groups/revoke", new { groupId = g1 })).StatusCode);
        results = await admin.CheckUsersAsync([userId], codes, subsystemId);
        Assert.False(PermissionFor(results, userId, "Leave"));
        Assert.False(PermissionFor(results, userId, "Request"));
        Assert.False(PermissionFor(results, userId, "Approve"));

        // Re-granting the same group at the same activity removes its deny.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{leaveId}/groups/grant", new { groupId = g1, includeDescendants = true })).StatusCode);
        results = await admin.CheckUsersAsync([userId], codes, subsystemId);
        Assert.True(PermissionFor(results, userId, "Approve"));

        // Removing the role from Approve only removes that role's grant; the direct user grant remains.
        Assert.Equal(HttpStatusCode.OK, (await admin.DeleteJsonAsync($"/api/v1/activities/{approveId}/roles/{r2}")).StatusCode);
        results = await admin.CheckUsersAsync([userId], codes, subsystemId);
        Assert.True(PermissionFor(results, userId, "Approve"));
        Assert.True(PermissionFor(results, userId, "Request"));

        var tree = await admin.GetJsonAsync($"/api/v1/access/tree?subjectType=user&subjectId={userId}");
        var approveTree = tree.Json.GetProperty("items").EnumerateArray().First(i => i.GetProperty("id").GetGuid() == approveId);
        Assert.True(approveTree.GetProperty("hasPermission").GetBoolean());
        Assert.Equal("green", approveTree.GetProperty("color").GetString());
    }

    [Fact]
    public async Task ManualAccessUpdate_DefersGrant_ButDeniesImmediately_AndRefreshApplies()
    {
        var admin = await fixture.AdminSessionAsync();
        await fixture.SetSettingsAsync(admin, s => s["manualAccessUpdate"] = true);
        try
        {
            var demo = await admin.CreateSubsystemAsync();
            var rootId = demo.GetProperty("id").GetGuid(); var subsystemId = demo.GetProperty("subsystemId").GetGuid(); var rootCode = demo.GetProperty("code").GetString()!;
            var username = UamsApiFixture.Unique("manual");
            var user = await admin.CreateUserAsync(subsystemId, username);
            var userId = user.GetProperty("id").GetGuid();
            var codes = new[] { rootCode, "Login" };
            var results = await admin.CheckUsersAsync([userId], codes, subsystemId);
            Assert.False(PermissionFor(results, userId, "Login"));
            var beforeVersion = results.EnumerateArray().First().GetProperty("accessVersion").GetInt64();

            Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{rootId}/users/grant", new { userIds = new[] { userId }, includeDescendants = true })).StatusCode);
            results = await admin.CheckUsersAsync([userId], codes, subsystemId);
            Assert.False(PermissionFor(results, userId, "Login"));
            Assert.Equal(beforeVersion, results.EnumerateArray().First().GetProperty("accessVersion").GetInt64());

            var refresh = await admin.PostJsonAsync("/api/v1/access/refresh", new { subsystemIds = new[] { subsystemId } });
            Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
            Assert.True(refresh.Json.GetProperty("refreshed").GetInt32() >= 1);
            results = await admin.CheckUsersAsync([userId], codes, subsystemId);
            Assert.True(PermissionFor(results, userId, "Login"));
            var afterVersion = results.EnumerateArray().First().GetProperty("accessVersion").GetInt64();
            Assert.True(afterVersion > beforeVersion);

            Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{rootId}/users/revoke", new { userIds = new[] { userId } })).StatusCode);
            results = await admin.CheckUsersAsync([userId], codes, subsystemId);
            Assert.False(PermissionFor(results, userId, "Login"));
            Assert.True(results.EnumerateArray().First().GetProperty("accessVersion").GetInt64() > afterVersion);
        }
        finally
        {
            await fixture.SetSettingsAsync(admin, s => s["manualAccessUpdate"] = false);
        }
    }

    [Fact]
    public async Task Sessions_OneActivePerUserSubsystem_ReLogin_Logout_Validate_AndAdminTerminate()
    {
        var admin = await fixture.AdminSessionAsync();
        var demo = await admin.CreateSubsystemAsync();
        var other = await admin.CreateSubsystemAsync("Other");
        var username = UamsApiFixture.Unique("session");
        var user = await admin.CreateUserAsync(demo.GetProperty("subsystemId").GetGuid(), username);
        var userId = user.GetProperty("id").GetGuid();
        var demoRootId = demo.GetProperty("id").GetGuid(); var otherRootId = other.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{demoRootId}/users/grant", new { userIds = new[] { userId }, includeDescendants = true })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{otherRootId}/users/grant", new { userIds = new[] { userId }, includeDescendants = true })).StatusCode);
        var demoCode = demo.GetProperty("code").GetString()!; var otherCode = other.GetProperty("code").GetString()!;

        var a = fixture.NewSession(); var b = fixture.NewSession();
        var first = await a.LoginAsync(username, "Passw0rd!", demoCode);
        Assert.Equal(200, first.StatusCodeInt);
        var sidA = first.Json.GetProperty("login").GetProperty("sessionId").GetGuid();
        var second = await b.LoginAsync(username, "Passw0rd!", demoCode);
        Assert.Equal(200, second.StatusCodeInt);
        var sidB = second.Json.GetProperty("login").GetProperty("sessionId").GetGuid();
        Assert.NotEqual(sidA, sidB);
        Assert.Equal(HttpStatusCode.Unauthorized, (await a.GetJsonAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await b.GetJsonAsync("/api/v1/me")).StatusCode);

        async Task<(int Count, List<JsonElement> Items)> ActiveForUser()
        {
            var active = await admin.GetJsonAsync($"/api/v1/sessions/active?search={username}&pageSize=50");
            var items = active.Json.GetProperty("items").EnumerateArray().Where(x => x.GetProperty("username").GetString() == username).ToList();
            return (items.Count, items);
        }
        var active = await ActiveForUser();
        Assert.Equal(1, active.Count);
        Assert.Equal(sidB, active.Items[0].GetProperty("id").GetGuid());

        var c = fixture.NewSession();
        var otherLogin = await c.LoginAsync(username, "Passw0rd!", otherCode);
        Assert.Equal(200, otherLogin.StatusCodeInt);
        var sidC = otherLogin.Json.GetProperty("login").GetProperty("sessionId").GetGuid();
        Assert.Equal(2, (await ActiveForUser()).Count);

        var d = fixture.NewSession();
        var relogin = await d.LoginAsync(username, "Passw0rd!", demoCode);
        Assert.Equal(200, relogin.StatusCodeInt);
        var sidD = relogin.Json.GetProperty("login").GetProperty("sessionId").GetGuid();
        Assert.Equal(2, (await ActiveForUser()).Count);
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.GetJsonAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.GetJsonAsync("/api/v1/me")).StatusCode);

        var report = await admin.GetJsonAsync($"/api/v1/reports/login?username={username}&pageSize=50");
        var items = report.Json.GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(items, i => i.GetProperty("resultText").GetString() == "ورود مجدد");
        Assert.Contains(items, i => i.GetProperty("exitReasonText").GetString() == "ورود هم‌زمان" && i.GetProperty("exitType").GetString() == "اجباری");

        var validate = await admin.PostJsonAsync("/api/v1/sessions/validate", new { sessionId = sidD });
        Assert.True(validate.Json.GetProperty("active").GetBoolean());
        Assert.Equal(sidD, validate.Json.GetProperty("sid").GetGuid());
        var terminate = await admin.PostJsonAsync("/api/v1/sessions/terminate", new { sid = sidD });
        Assert.Equal(HttpStatusCode.OK, terminate.StatusCode);
        Assert.Equal(1, terminate.Json.GetProperty("terminated").GetInt32());
        Assert.Equal("AdminTerminated", terminate.Json.GetProperty("terminations")[0].GetProperty("reason").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await d.GetJsonAsync("/api/v1/me")).StatusCode);
        Assert.False((await admin.PostJsonAsync("/api/v1/sessions/validate", new { sessionId = sidD })).Json.GetProperty("active").GetBoolean());
        Assert.Equal(HttpStatusCode.OK, (await c.GetJsonAsync("/api/v1/me")).StatusCode);

        var logout = await d.SendRawAsync(HttpMethod.Post, "/api/v1/auth/logout");
        // session D was already terminated; logout with that cookie is unauthorized, which is also fail-closed.
        Assert.Equal(HttpStatusCode.Unauthorized, logout.StatusCode);
    }

    [Fact]
    public async Task Lockout_PasswordReset_Unlocks_And_CaptchaChallenge_IsOneAttempt()
    {
        var admin = await fixture.AdminSessionAsync();
        await fixture.SetSettingsAsync(admin, s => { s["captchaThreshold"] = 10; s["lockoutThreshold"] = 5; s["originWaitMinutes"] = 5; s["requireTwoFactor"] = false; s["manualAccessUpdate"] = false; });
        try
        {
            var demo = await admin.CreateSubsystemAsync();
            var rootId = demo.GetProperty("id").GetGuid(); var subsystemId = demo.GetProperty("subsystemId").GetGuid(); var code = demo.GetProperty("code").GetString()!;
            var username = UamsApiFixture.Unique("lock");
            var user = await admin.CreateUserAsync(subsystemId, username, "Valid@123");
            var userId = user.GetProperty("id").GetGuid();
            Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{rootId}/users/grant", new { userIds = new[] { userId }, includeDescendants = true })).StatusCode);

            for (var i = 0; i < 5; i++)
            {
                var wrong = await fixture.NewSession().LoginAsync(username, "Wrong@123", code);
                Assert.Equal(422, wrong.StatusCodeInt);
                Assert.Equal("invalid_credentials", wrong.Json.GetProperty("code").GetString());
            }
            var locked = await fixture.NewSession().LoginAsync(username, "Valid@123", code);
            Assert.Equal(422, locked.StatusCodeInt);
            Assert.Equal("account_locked", locked.Json.GetProperty("code").GetString());

            var reset = await admin.PostJsonAsync($"/api/v1/users/{userId}/reset-password", new { newPassword = "NewPass@123", confirmPassword = "NewPass@123" });
            Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
            var ok = await fixture.NewSession().LoginAsync(username, "NewPass@123", code);
            Assert.Equal(200, ok.StatusCodeInt);

            await fixture.SetSettingsAsync(admin, s => s["captchaThreshold"] = 1);
            var captchaClient = fixture.NewSession();
            var need = await captchaClient.LoginAsync(username, "NewPass@123", code);
            Assert.Equal(422, need.StatusCodeInt);
            Assert.Equal("captcha_required", need.Json.GetProperty("code").GetString());
            var firstCaptchaId = need.Json.GetProperty("captcha").GetProperty("captchaId").GetGuid();
            Assert.StartsWith("data:image/svg+xml;base64,", need.Json.GetProperty("captcha").GetProperty("imageDataUrl").GetString());

            var invalid = await captchaClient.LoginAsync(username, "NewPass@123", code, firstCaptchaId.ToString(), "AAAAA");
            Assert.Equal(422, invalid.StatusCodeInt);
            Assert.Equal("captcha_invalid", invalid.Json.GetProperty("code").GetString());
            var secondCaptchaId = invalid.Json.GetProperty("captcha").GetProperty("captchaId").GetGuid();
            Assert.NotEqual(firstCaptchaId, secondCaptchaId);
        }
        finally
        {
            await fixture.SetSettingsAsync(admin, s => { s["captchaThreshold"] = 3; s["lockoutThreshold"] = 5; });
        }
    }

    [Fact]
    public async Task Settings_Validation_IpRanges_Reports_ActivityAudit_And_Outbox_Once()
    {
        var admin = await fixture.AdminSessionAsync();
        var settings = await admin.GetJsonAsync("/api/v1/settings");
        var original = JsonNode.Parse(settings.Json.GetProperty("settings").GetRawText())!.AsObject();
        var invalidSettings = JsonNode.Parse(original.ToJsonString())!.AsObject();
        invalidSettings["sessionValidityHours"] = 0;
        var invalid = await admin.PutJsonAsync("/api/v1/settings", invalidSettings);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.True(invalid.Json.TryGetProperty("errors", out _));

        var invalidRange = await admin.PostJsonAsync("/api/v1/settings/ip-ranges", new { startIp = "10.0.0.10", endIp = "10.0.0.1" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidRange.StatusCode);
        var addedRange = await admin.PostJsonAsync("/api/v1/settings/ip-ranges", new { startIp = "10.1.0.1", endIp = "10.1.0.9" });
        Assert.Equal(HttpStatusCode.OK, addedRange.StatusCode);
        var rangeId = addedRange.Json.GetProperty("range").GetProperty("id").GetGuid();
        var withRange = await admin.GetJsonAsync("/api/v1/settings");
        Assert.Contains(withRange.Json.GetProperty("allowedIpRanges").EnumerateArray(), r => r.GetProperty("id").GetGuid() == rangeId);
        var removedRange = await admin.DeleteJsonAsync($"/api/v1/settings/ip-ranges/{rangeId}");
        Assert.Equal(HttpStatusCode.OK, removedRange.StatusCode);
        Assert.Equal("تنظیمات ثبت شد", removedRange.Json.GetProperty("message").GetString());

        var tooLong = await admin.GetJsonAsync("/api/v1/reports/login?startDate=2026-01-01&endDate=2026-01-11");
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        var badDates = await admin.GetJsonAsync("/api/v1/reports/login?startDate=2026-01-10&endDate=2026-01-01");
        Assert.Equal(HttpStatusCode.BadRequest, badDates.StatusCode);

        await fixture.SetSettingsAsync(admin, s => { s["enableUserActivityLogging"] = true; s["enableEditorWorkspace"] = true; });
        Assert.Equal(HttpStatusCode.OK, (await admin.GetJsonAsync("/api/v1/users?pageSize=5")).StatusCode);
        var activityReport = await admin.GetJsonAsync("/api/v1/reports/activity?pageSize=50");
        Assert.Equal(HttpStatusCode.OK, activityReport.StatusCode);
        var activityItems = activityReport.Json.GetProperty("items").EnumerateArray().ToList();
        Assert.Contains(activityItems, a => a.GetProperty("actionType").GetString() == "FormOpened" && a.GetProperty("form").GetString() == "کاربران");

        // Personal login report scope for a user without the advanced-report permission.
        var fullTree = (await admin.GetJsonAsync("/api/v1/activities/tree")).Json.GetProperty("activities").EnumerateArray().ToList();
        var uamsRootRow = fullTree.First(a => a.GetProperty("parentId").ValueKind == JsonValueKind.Null && a.GetProperty("subsystemCode").GetString() == "UAMS");
        var uamsRootId = uamsRootRow.GetProperty("id").GetGuid();
        var uamsLoginId = fullTree.First(a => a.GetProperty("subsystemId").GetGuid() == uamsRootRow.GetProperty("subsystemId").GetGuid() && a.GetProperty("isLoginActivity").GetBoolean()).GetProperty("id").GetGuid();
        var plainName = UamsApiFixture.Unique("plain");
        var uamsSubsystemId = uamsRootRow.GetProperty("subsystemId").GetGuid();
        var plainUser = await admin.CreateUserAsync(uamsSubsystemId, plainName);
        var plainId = plainUser.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await admin.PostJsonAsync($"/api/v1/activities/{uamsLoginId}/users/grant", new { userIds = new[] { plainId }, includeDescendants = false })).StatusCode);
        var plainSession = fixture.NewSession();
        Assert.Equal(200, (await plainSession.LoginAsync(plainName, "Passw0rd!", "UAMS")).StatusCodeInt);
        var personal = await plainSession.GetJsonAsync("/api/v1/reports/login?pageSize=20");
        Assert.Equal(HttpStatusCode.OK, personal.StatusCode);
        Assert.True(personal.Json.GetProperty("isPersonalOnly").GetBoolean());
        Assert.All(personal.Json.GetProperty("items").EnumerateArray(), i => Assert.Equal(plainName, i.GetProperty("username").GetString()));

        var plainChanges = await plainSession.GetJsonAsync("/api/v1/reports/changes");
        Assert.Equal(HttpStatusCode.Forbidden, plainChanges.StatusCode);
        var settingsForPlain = await plainSession.GetJsonAsync("/api/v1/settings");
        Assert.Equal(HttpStatusCode.Forbidden, settingsForPlain.StatusCode);

        // Editor workspace request is emitted once at creation and not again when the account is edited later.
        var workspaceSub = await admin.CreateSubsystemAsync("Work");
        var wsRootId = workspaceSub.GetProperty("id").GetGuid(); var wsSubsystemId = workspaceSub.GetProperty("subsystemId").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await admin.PutJsonAsync($"/api/v1/activities/{wsRootId}", new { title = "زیرسامانه فضای کاری", category = "آزمون", isEnabled = true, requiresEditor = true, isRegional = false, metadataJson = (string?)null })).StatusCode);
        var editorName = UamsApiFixture.Unique("editor");
        var editor = await admin.CreateUserAsync(wsSubsystemId, editorName, isEditor: true);
        var editorId = editor.GetProperty("id").GetGuid();
        async Task<int> WorkspaceEvents()
        {
            await using var scope = fixture.Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<UamsDbContext>();
            return await db.OutboxEvents.CountAsync(e => e.Type == "WorkspaceRequested" && e.AggregateId == editorId.ToString());
        }
        Assert.Equal(1, await WorkspaceEvents());
        var edit = await admin.PutJsonAsync($"/api/v1/users/{editorId}", new { displayName = "نام ویرایش‌شده", phoneNumber = (string?)null, expiresAtUtc = (DateTime?)null, subsystemId = wsSubsystemId, isEditor = true, isActive = true });
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        Assert.Equal(1, await WorkspaceEvents());

        var integrity = await admin.GetJsonAsync("/api/v1/reports/integrity/login");
        Assert.True(integrity.Json.GetProperty("valid").GetBoolean(), integrity.Json.ToString());
    }

    [Fact]
    public async Task AuditIntegrity_DetectsTampering_AndRecoversAfterRestore()
    {
        var admin = await fixture.AdminSessionAsync();
        long id; string original;
        await using (var readScope = fixture.Factory.Services.CreateAsyncScope())
        {
            var readDb = readScope.ServiceProvider.GetRequiredService<UamsDbContext>();
            var row = await readDb.ChangeLogs.AsNoTracking().OrderByDescending(x => x.Id).FirstAsync();
            id = row.Id; original = row.Description;
        }
        await using var rawScope = fixture.Factory.Services.CreateAsyncScope();
        var rawDb = rawScope.ServiceProvider.GetRequiredService<UamsDbContext>();
        await rawDb.Database.OpenConnectionAsync();
        var connection = (NpgsqlConnection)rawDb.Database.GetDbConnection();
        await using (var cmd = new NpgsqlCommand("ALTER TABLE audit.change_log DISABLE TRIGGER trg_change_log_append_only", connection)) await cmd.ExecuteNonQueryAsync();
        try
        {
            await using (var cmd = new NpgsqlCommand("UPDATE audit.change_log SET description = 'tampered-description' WHERE id = @id", connection))
            {
                cmd.Parameters.AddWithValue("id", id);
                await cmd.ExecuteNonQueryAsync();
            }
            var tampered = await admin.GetJsonAsync("/api/v1/reports/integrity/change");
            Assert.False(tampered.Json.GetProperty("valid").GetBoolean());
            Assert.Equal(id, tampered.Json.GetProperty("firstInvalidId").GetInt64());
        }
        finally
        {
            await using (var cmd = new NpgsqlCommand("UPDATE audit.change_log SET description = @description WHERE id = @id", connection))
            {
                cmd.Parameters.AddWithValue("id", id);
                cmd.Parameters.AddWithValue("description", original);
                await cmd.ExecuteNonQueryAsync();
            }
            await using (var cmd = new NpgsqlCommand("ALTER TABLE audit.change_log ENABLE TRIGGER trg_change_log_append_only", connection)) await cmd.ExecuteNonQueryAsync();
        }
        var restored = await admin.GetJsonAsync("/api/v1/reports/integrity/change");
        Assert.True(restored.Json.GetProperty("valid").GetBoolean());
        await using var blocked = new NpgsqlCommand("DELETE FROM audit.change_log WHERE id = @id", connection);
        blocked.Parameters.AddWithValue("id", id);
        await Assert.ThrowsAsync<PostgresException>(() => blocked.ExecuteNonQueryAsync());
        await rawDb.Database.CloseConnectionAsync();
    }

    [Fact]
    public async Task Oidc_Discovery_And_ClientCredentials_AreFunctional()
    {
        var anon = fixture.NewSession();
        var discovery = await anon.GetJsonAsync("/.well-known/openid-configuration");
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        Assert.EndsWith("/connect/authorize", discovery.Json.GetProperty("authorization_endpoint").GetString());
        Assert.EndsWith("/connect/token", discovery.Json.GetProperty("token_endpoint").GetString());
        Assert.Contains("S256", discovery.Json.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(x => x.GetString()));

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials", ["client_id"] = "uams-test-client", ["client_secret"] = "uams-test-secret", ["scope"] = "uams.api"
        });
        using var response = await anon.Client.PostAsync("/connect/token", content);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, body);
        var token = JsonDocument.Parse(body).RootElement;
        Assert.Equal("Bearer", token.GetProperty("token_type").GetString());
        Assert.False(string.IsNullOrWhiteSpace(token.GetProperty("access_token").GetString()));

        // A BFF/service can validate a live session online with its OAuth access token.
        var admin = await fixture.AdminSessionAsync();
        var adminSessionId = (await admin.GetJsonAsync("/api/v1/me")).Json.GetProperty("sessionId").GetGuid();
        using var validateRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/sessions/validate")
        {
            Content = JsonContent.Create(new { sessionId = adminSessionId })
        };
        validateRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("access_token").GetString());
        using var validateResponse = await anon.Client.SendAsync(validateRequest);
        var validateBody = JsonDocument.Parse(await validateResponse.Content.ReadAsStringAsync()).RootElement;
        Assert.True(validateResponse.IsSuccessStatusCode, validateBody.ToString());
        Assert.True(validateBody.GetProperty("active").GetBoolean());

        // A client-credentials token has no user session and must not be able to read user decisions.
        using var batchRequest = new HttpRequestMessage(HttpMethod.Post, "/api/v1/access/check-batch")
        {
            Content = JsonContent.Create(new { activities = new[] { "Login" } })
        };
        batchRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.GetProperty("access_token").GetString());
        using var batchResponse = await anon.Client.SendAsync(batchRequest);
        Assert.Equal(HttpStatusCode.Forbidden, batchResponse.StatusCode);
    }

    [Fact]
    public async Task WebGis_SubsystemNode_RolesGroupsAndScopedDemoAccess_AreSeededInUams()
    {
        var admin = await fixture.AdminSessionAsync();
        var tree = (await admin.GetJsonAsync("/api/v1/activities/tree")).Json.GetProperty("activities").EnumerateArray().ToList();
        var webgisRoot = tree.First(a => a.GetProperty("parentId").ValueKind == JsonValueKind.Null && a.GetProperty("subsystemCode").GetString() == "WEBGIS");
        var webgisActivities = tree.Where(a => a.GetProperty("subsystemId").GetGuid() == webgisRoot.GetProperty("subsystemId").GetGuid()).ToList();
        var codes = webgisActivities.Select(a => a.GetProperty("code").GetString()).ToHashSet();
        foreach (var required in new[]
                 {
                     "Login", "WebGIS.Map.View", "WebGIS.Map.Profiles", "WebGIS.Map.Basemaps", "WebGIS.Map.Print",
                     "WebGIS.Equipment.View", "WebGIS.Equipment.Create", "WebGIS.Equipment.Update", "WebGIS.Equipment.Delete",
                     "WebGIS.Templates.Execute", "WebGIS.Versioning.EditPrivate", "WebGIS.Versioning.Reconcile", "WebGIS.Versioning.Post",
                     "WebGIS.Network.SetFlow", "WebGIS.Network.Trace", "WebGIS.Administration.Layers",
                     "WebGIS.Administration.SystemProfile", "WebGIS.Reports.Run", "WebGIS.Dashboards.View",
                     "WebGIS.Field.Import", "WebGIS.Field.Review", "WebGIS.Overlays.Manage", "WebGIS.Devices.Manage",
                     "WebGIS.Areas", "WebGIS.Areas.AM-01", "WebGIS.Areas.AM-02", "WebGIS.Areas.AM-03"
                 })
            Assert.Contains(required, codes);
        Assert.Equal(44, webgisActivities.Count);

        var roles = (await admin.GetJsonAsync("/api/v1/roles?search=WebGIS&pageSize=100")).Json.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("nameEn").GetString()).ToList();
        Assert.Contains("WebGIS Viewer", roles);
        Assert.Contains("WebGIS Editor", roles);
        Assert.Contains("WebGIS Manager", roles);
        var groups = (await admin.GetJsonAsync("/api/v1/groups?search=WebGIS&pageSize=100")).Json.GetProperty("items").EnumerateArray().Select(g => g.GetProperty("nameEn").GetString()).ToList();
        Assert.Contains("WebGIS Viewers", groups);
        Assert.Contains("WebGIS Editors", groups);
        Assert.Contains("WebGIS Managers", groups);

        // A normal WebGIS viewer can authenticate for the WEBGIS subsystem and gets only viewer-level nodes.
        // Node grants include descendants for roles, so this also proves no broad branch grant leaked admin rights.
        var viewer = fixture.NewSession();
        var login = await viewer.LoginAsync("webgisuser", "WebGis@12345", "WEBGIS");
        Assert.Equal(200, login.StatusCodeInt);
        Assert.Equal("webgisuser", login.Json.GetProperty("login").GetProperty("username").GetString());
        var checks = await viewer.PostJsonAsync("/api/v1/access/check-batch", new
        {
            activities = new[]
            {
                "WebGIS.Map.View", "WebGIS.Equipment.View", "WebGIS.Equipment.Create", "WebGIS.Reports.Run",
                "WebGIS.Reports.Manage", "WebGIS.Administration.Layers", "WebGIS.Versioning.Post", "WebGIS.Network.Trace", "WebGIS.Network.SetFlow",
                "WebGIS.Areas.AM-01", "WebGIS.Areas.AM-02", "WebGIS.Areas.AM-03"
            }
        });
        Assert.Equal(HttpStatusCode.OK, checks.StatusCode);
        var decisions = checks.Json.GetProperty("decisions").EnumerateArray().ToDictionary(d => d.GetProperty("activity").GetString()!, d => d.GetProperty("canExecute").GetBoolean());
        Assert.True(decisions["WebGIS.Map.View"]);
        Assert.True(decisions["WebGIS.Equipment.View"]);
        Assert.True(decisions["WebGIS.Reports.Run"]);
        Assert.True(decisions["WebGIS.Network.Trace"]);
        Assert.False(decisions["WebGIS.Equipment.Create"]);
        Assert.False(decisions["WebGIS.Reports.Manage"]);
        Assert.False(decisions["WebGIS.Administration.Layers"]);
        Assert.False(decisions["WebGIS.Versioning.Post"]);
        Assert.False(decisions["WebGIS.Network.SetFlow"]);
        Assert.True(decisions["WebGIS.Areas.AM-01"]);
        Assert.False(decisions["WebGIS.Areas.AM-02"]);
        Assert.False(decisions["WebGIS.Areas.AM-03"]);

        var editor = fixture.NewSession();
        var editorLogin = await editor.LoginAsync("webgiseditor", "WebGis@12345", "WEBGIS");
        Assert.Equal(200, editorLogin.StatusCodeInt);
        var editorChecks = await editor.PostJsonAsync("/api/v1/access/check-batch", new { activities = new[] { "WebGIS.Equipment.Create", "WebGIS.Versioning.Post", "WebGIS.Administration.Layers", "WebGIS.Areas.AM-01", "WebGIS.Areas.AM-02", "WebGIS.Areas.AM-03" } });
        var editorDecisions = editorChecks.Json.GetProperty("decisions").EnumerateArray().ToDictionary(d => d.GetProperty("activity").GetString()!, d => d.GetProperty("canExecute").GetBoolean());
        Assert.True(editorDecisions["WebGIS.Equipment.Create"]);
        Assert.False(editorDecisions["WebGIS.Versioning.Post"]);
        Assert.False(editorDecisions["WebGIS.Administration.Layers"]);
        Assert.True(editorDecisions["WebGIS.Areas.AM-01"]);
        Assert.True(editorDecisions["WebGIS.Areas.AM-02"]);
        Assert.False(editorDecisions["WebGIS.Areas.AM-03"]);
    }
}
