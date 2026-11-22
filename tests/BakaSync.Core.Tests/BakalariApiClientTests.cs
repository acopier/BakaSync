using System.Net;
using System.Text;
using BakaSync.Infrastructure.Api;
using Microsoft.Extensions.Logging.Abstractions;

namespace BakaSync.Core.Tests;

public sealed class BakalariApiClientTests
{
    private static readonly Uri School = new("https://school.example/bakalari/");

    [Fact]
    public async Task LoginPostsFormCredentialsAndDecodesTokens()
    {
        var handler = StubHandler.Json("""
            {
              "access_token": "access-1",
              "refresh_token": "refresh-1",
              "expires_in": 3600,
              "token_type": "Bearer",
              "bak:ApiVersion": "3.14.0"
            }
            """);

        var result = await Client(handler).LoginAsync(School, "student", "secret", CancellationToken.None);

        Assert.Equal("access-1", result.AccessToken);
        Assert.Equal("refresh-1", result.RefreshToken);
        Assert.Equal(TimeSpan.FromHours(1), result.ExpiresIn);
        Assert.Equal("3.14.0", result.ApiVersion);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://school.example/bakalari/api/login", request.RequestUri!.AbsoluteUri);
        Assert.Equal("application/json", request.Headers.Accept.Single().MediaType);

        var form = handler.Bodies[0];
        Assert.Contains("client_id=ANDR", form);
        Assert.Contains("grant_type=password", form);
        Assert.Contains("username=student", form);
        Assert.Contains("password=secret", form);
    }

    [Fact]
    public async Task LoginFailureIncludesTheServerError()
    {
        var handler = StubHandler.Status(
            HttpStatusCode.BadRequest,
            """{"error":"invalid_grant","error_description":"Invalid username or password."}""");

        var exception = await Assert.ThrowsAsync<BakalariAuthenticationException>(
            () => Client(handler).LoginAsync(School, "student", "wrong", CancellationToken.None));

        Assert.Contains("Invalid username or password", exception.Message);
    }

    [Fact]
    public async Task RefreshUsesTheRefreshTokenGrant()
    {
        var handler = StubHandler.Json("""
            {"access_token":"a2","refresh_token":"r2","expires_in":600}
            """);

        var result = await Client(handler).RefreshAsync(School, "r1", CancellationToken.None);

        Assert.Equal("a2", result.AccessToken);
        Assert.Contains("grant_type=refresh_token", handler.Bodies[0]);
        Assert.Contains("refresh_token=r1", handler.Bodies[0]);
    }

    [Fact]
    public async Task GetUserMapsClassAndSchoolInformation()
    {
        var handler = StubHandler.Json("""
            {
              "UserUID": "1234/moje_id",
              "FullName": "Příjmení Jméno, X.A",
              "Class": { "Id": "XL", "Abbrev": "X.A", "Name": "X. A" },
              "SchoolOrganizationName": " škola ",
              "UserType": "parents"
            }
            """);

        var user = await Client(handler).GetUserAsync(School, "access", CancellationToken.None);

        Assert.Equal("1234/moje_id", user.UserId);
        Assert.Equal("Příjmení Jméno, X.A", user.FullName);
        Assert.Equal("X.A", user.ClassAbbrev);
        Assert.Equal("X. A", user.ClassName);
        Assert.Equal(" škola ", user.SchoolName);
        Assert.Equal("parents", user.UserType);
        Assert.Equal("Bearer access", handler.Requests[0].Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task GetTimetableFetchesEveryOverlappingWeekAndResolvesLookups()
    {
        var handler = StubHandler.Json("""
            {
              "Hours": [
                { "Id": 3, "Caption": "1", "BeginTime": "8:00", "EndTime": "8:45" }
              ],
              "Days": [
                {
                  "Date": "2026-11-18T00:00:00+01:00",
                  "DayOfWeek": 3,
                  "DayType": "WorkDay",
                  "Atoms": [
                    {
                      "HourId": 3,
                      "GroupIds": ["0C"],
                      "SubjectId": " 6",
                      "TeacherId": "T1",
                      "RoomId": "R1",
                      "Theme": "Rovnice"
                    }
                  ]
                }
              ],
              "Subjects": [{ "Id": " 6", "Abbrev": "M", "Name": "Matematika" }],
              "Teachers": [{ "Id": "T1", "Abbrev": "No", "Name": "Novák Jan" }],
              "Rooms": [{ "Id": "R1", "Abbrev": "101", "Name": "Room 101" }],
              "Groups": [{ "Id": "0C", "Abbrev": "X.A", "Name": "X. A" }]
            }
            """);

        var snapshot = await Client(handler).GetTimetableAsync(
            School,
            "access",
            new DateOnly(2026, 11, 18),
            new DateOnly(2026, 11, 24),
            CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Contains("date=2026-11-16", handler.Requests[0].RequestUri!.Query);
        Assert.Contains("date=2026-11-23", handler.Requests[1].RequestUri!.Query);

        var day = Assert.Single(snapshot.Days);
        Assert.Equal(new DateOnly(2026, 11, 18), day.Date);
        Assert.Equal(TimeSpan.FromHours(1), day.UtcOffset);

        var atom = Assert.Single(day.Atoms);
        Assert.Equal("Matematika", atom.SubjectName);
        Assert.Equal("M", atom.SubjectAbbrev);
        Assert.Equal("Novák Jan", atom.TeacherName);
        Assert.Equal("Room 101", atom.RoomName);
        Assert.Equal("X.A", atom.GroupName);
        Assert.Equal("Rovnice", atom.Theme);
    }

    [Fact]
    public async Task GetSubstitutionsParsesDatesPeriodsAndChangeTypes()
    {
        var handler = StubHandler.Json("""
            {
              "From": "2026-11-16T00:00:00+01:00",
              "To": "2026-11-30T00:00:00+01:00",
              "Changes": [
                {
                  "ChangeSubject": null,
                  "Day": "2026-11-18T00:00:00+01:00",
                  "Hours": "3. - 4. hod",
                  "ChangeType": "Canceled",
                  "Description": "přednáška",
                  "Time": "10:00 - 11:40",
                  "TypeAbbrev": null,
                  "TypeName": null
                }
              ]
            }
            """);

        var substitutions = await Client(handler).GetSubstitutionsAsync(
            School, "access", new DateOnly(2026, 11, 16), CancellationToken.None);

        var change = Assert.Single(substitutions);
        Assert.Equal(new DateOnly(2026, 11, 18), change.Date);
        Assert.Equal(3, change.FirstPeriod);
        Assert.Equal("Canceled", change.ChangeType);
        Assert.Equal("přednáška", change.Description);
        Assert.Contains("from=2026-11-16", handler.Requests[0].RequestUri!.Query);
    }

    [Fact]
    public async Task GetMyEventsParsesTimesMetadataAndSendsTheFromDate()
    {
        var handler = StubHandler.Json("""
            {
              "Events": [
                {
                  "Id": "TBVQN",
                  "Title": "Název události",
                  "Description": "",
                  "Times": [
                    {
                      "WholeDay": true,
                      "StartTime": "2019-09-02T00:00:00+02:00",
                      "EndTime": "2019-09-02T23:59:00+02:00"
                    },
                    {
                      "WholeDay": false,
                      "StartTime": "2019-09-03T08:00:00+02:00",
                      "EndTime": "2019-09-03T10:45:00+02:00"
                    }
                  ],
                  "EventType": { "Id": "SA", "Abbrev": "škol", "Name": "školní akce" },
                  "Classes": [{ "Id": "XS", "Abbrev": "1.A", "Name": "1. A" }],
                  "Teachers": [{ "Id": "U 12", "Abbrev": "Ha", "Name": "Příjmení jméno" }],
                  "Rooms": [{ "Id": "SR", "Abbrev": "1a", "Name": "" }],
                  "Students": [{ "Id": "GQ1DS", "Abbrev": "", "Name": "Příjmení Jméno" }],
                  "Note": null,
                  "DateChanged": "2019-08-30T10:30:00+02:00"
                }
              ]
            }
            """);

        var events = await Client(handler).GetMyEventsAsync(
            School, "access", new DateOnly(2019, 9, 1), CancellationToken.None);

        var schoolEvent = Assert.Single(events);
        Assert.Equal("TBVQN", schoolEvent.Id);
        Assert.Equal("Název události", schoolEvent.Title);
        Assert.Null(schoolEvent.Description);
        Assert.Equal(2, schoolEvent.Times.Count);
        Assert.True(schoolEvent.Times[0].WholeDay);
        Assert.Equal(TimeSpan.FromHours(2), schoolEvent.Times[1].StartsAt.Offset);
        Assert.Equal("školní akce", schoolEvent.TypeLabel);
        Assert.Equal("1a", schoolEvent.Location);
        Assert.Equal("Příjmení jméno", schoolEvent.Teachers[0].Name);
        Assert.Equal(new DateTimeOffset(2019, 8, 30, 10, 30, 0, TimeSpan.FromHours(2)), schoolEvent.ChangedAt);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://school.example/bakalari/api/3/events/my?from=2019-09-01", request.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer access", request.Headers.Authorization!.ToString());
    }

    [Fact]
    public async Task GetMyEventsAcceptsTheServerDateChangedSentinel()
    {
        var handler = StubHandler.Json("""
            {
              "Events": [
                {
                  "Id": "ZMAVP",
                  "Title": "Ředitelské volno",
                  "Times": [{
                    "WholeDay": true,
                    "StartTime": "2026-11-16T00:00:00+01:00",
                    "EndTime": "2026-11-16T23:59:00+01:00"
                  }],
                  "DateChanged": "0001-01-01T00:00:00+01:00"
                }
              ]
            }
            """);

        var events = await Client(handler).GetMyEventsAsync(
            School, "access", new DateOnly(2026, 11, 15), CancellationToken.None);

        var schoolEvent = Assert.Single(events);
        Assert.Equal("ZMAVP", schoolEvent.Id);
        Assert.Null(schoolEvent.ChangedAt);
    }

    [Fact]
    public async Task GetMyEventsSkipsEntriesWithoutAnId()
    {
        var handler = StubHandler.Json("""
            {
              "Events": [
                { "Id": "", "Title": "Ignored" },
                { "Id": "EV1", "Title": "Kept" }
              ]
            }
            """);

        var events = await Client(handler).GetMyEventsAsync(
            School, "access", new DateOnly(2026, 11, 17), CancellationToken.None);

        var schoolEvent = Assert.Single(events);
        Assert.Equal("EV1", schoolEvent.Id);
    }

    [Fact]
    public async Task UnauthorizedResponsesBecomeAuthenticationExceptions()
    {
        var handler = StubHandler.Status(HttpStatusCode.Unauthorized, "{}");

        await Assert.ThrowsAsync<BakalariAuthenticationException>(
            () => Client(handler).GetUserAsync(School, "expired", CancellationToken.None));
    }

    [Fact]
    public async Task ServerErrorsBecomeTransientApiExceptions()
    {
        var handler = StubHandler.Status(HttpStatusCode.InternalServerError, "{}");

        var exception = await Assert.ThrowsAsync<BakalariApiException>(
            () => Client(handler).GetUserAsync(School, "access", CancellationToken.None));

        Assert.Equal(500, exception.StatusCode);
        Assert.True(exception.IsTransient);
    }

    [Fact]
    public async Task ClientErrorsBecomePermanentApiExceptions()
    {
        var handler = StubHandler.Status(HttpStatusCode.BadRequest, """{"Message":"Bad request"}""");

        var exception = await Assert.ThrowsAsync<BakalariApiException>(
            () => Client(handler).GetUserAsync(School, "access", CancellationToken.None));

        Assert.Equal(400, exception.StatusCode);
        Assert.False(exception.IsTransient);
        Assert.Equal("Bad request", exception.Message);
    }

    [Fact]
    public async Task TransportFailuresBecomeNetworkExceptions()
    {
        var handler = StubHandler.Throws(new HttpRequestException("offline"));

        await Assert.ThrowsAsync<BakalariNetworkException>(
            () => Client(handler).GetUserAsync(School, "access", CancellationToken.None));
    }

    [Fact]
    public async Task UnexpectedJsonBecomesAProtocolException()
    {
        var handler = StubHandler.Json("not json");

        await Assert.ThrowsAsync<BakalariProtocolException>(
            () => Client(handler).GetUserAsync(School, "access", CancellationToken.None));
    }

    private static BakalariApiClient Client(HttpMessageHandler handler) => new(
        new HttpClient(handler),
        new ManualTimeProvider(),
        NullLogger<BakalariApiClient>.Instance);

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _respond;

        private StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) => _respond = respond;

        public List<HttpRequestMessage> Requests { get; } = [];

        public List<string> Bodies { get; } = [];

        public static StubHandler Json(string json) => new(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        }));

        public static StubHandler Status(HttpStatusCode status, string body) => new(_ =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            }));

        public static StubHandler Throws(Exception exception) => new(_ => Task.FromException<HttpResponseMessage>(exception));

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken));

            return await _respond(request);
        }
    }
}
