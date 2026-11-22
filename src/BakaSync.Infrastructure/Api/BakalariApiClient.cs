using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BakaSync.Core;
using BakaSync.Core.Abstractions;
using BakaSync.Core.Models;
using BakaSync.Core.Sync;
using Microsoft.Extensions.Logging;

namespace BakaSync.Infrastructure.Api;

/// <summary>
/// Stateless Bakaláři API v3 client. Authentication state is passed in by the
/// caller; tokens are never cached here.
/// </summary>
public sealed class BakalariApiClient : IBakalariClient
{
    private const string LoginPath = "api/login";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly ILogger<BakalariApiClient> _log;

    public BakalariApiClient(
        HttpClient http,
        TimeProvider time,
        ILogger<BakalariApiClient> log)
    {
        _http = http;
        _time = time;
        _log = log;
    }

    public Task<BakalariLoginResult> LoginAsync(
        Uri schoolBaseUrl,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var form = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("client_id", "ANDR"),
            new KeyValuePair<string, string>("grant_type", "password"),
            new KeyValuePair<string, string>("username", username),
            new KeyValuePair<string, string>("password", password)
        ]);

        return LoginCoreAsync(schoolBaseUrl, form, cancellationToken);
    }

    public Task<BakalariLoginResult> RefreshAsync(
        Uri schoolBaseUrl,
        string refreshToken,
        CancellationToken cancellationToken)
    {
        var form = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>("client_id", "ANDR"),
            new KeyValuePair<string, string>("grant_type", "refresh_token"),
            new KeyValuePair<string, string>("refresh_token", refreshToken)
        ]);

        return LoginCoreAsync(schoolBaseUrl, form, cancellationToken);
    }

    public async Task<BakalariUser> GetUserAsync(
        Uri schoolBaseUrl,
        string accessToken,
        CancellationToken cancellationToken)
    {
        var dto = await GetJsonAsync<UserDto>(schoolBaseUrl, "api/3/user", accessToken, cancellationToken);
        if (string.IsNullOrWhiteSpace(dto.UserUid))
        {
            throw new BakalariProtocolException("The user response did not contain a user id.");
        }

        return new BakalariUser
        {
            UserId = dto.UserUid,
            FullName = dto.FullName,
            ClassAbbrev = dto.Class?.Abbrev,
            ClassName = dto.Class?.Name,
            SchoolName = dto.SchoolOrganizationName,
            UserType = dto.UserType
        };
    }

    public async Task<TimetableSnapshot> GetTimetableAsync(
        Uri schoolBaseUrl,
        string accessToken,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        var days = new Dictionary<DateOnly, TimetableDay>();
        var hours = new Dictionary<int, TimetableHour>();

        foreach (var weekStart in EnumerateWeekStarts(from, to))
        {
            var date = weekStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var dto = await GetJsonAsync<TimetableDto>(
                schoolBaseUrl,
                $"api/3/timetable/actual?date={date}",
                accessToken,
                cancellationToken);

            MergeTimetable(dto, days, hours);
        }

        return BuildSnapshot(days, hours, from, to);
    }

    public async Task<TimetableSnapshot> GetPermanentTimetableAsync(
        Uri schoolBaseUrl,
        string accessToken,
        CancellationToken cancellationToken)
    {
        var dto = await GetJsonAsync<TimetableDto>(
            schoolBaseUrl,
            "api/3/timetable/permanent",
            accessToken,
            cancellationToken);

        var days = new Dictionary<DateOnly, TimetableDay>();
        var hours = new Dictionary<int, TimetableHour>();
        MergeTimetable(dto, days, hours);

        return new TimetableSnapshot
        {
            Days = [.. days.Values.OrderBy(d => d.Date)],
            Hours = [.. hours.Values.OrderBy(h => h.Id)],
            RetrievedAtUtc = _time.GetUtcNow()
        };
    }

    public async Task<IReadOnlyList<Substitution>> GetSubstitutionsAsync(
        Uri schoolBaseUrl,
        string accessToken,
        DateOnly from,
        CancellationToken cancellationToken)
    {
        var date = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var dto = await GetJsonAsync<SubstitutionsDto>(
            schoolBaseUrl,
            $"api/3/substitutions?from={date}",
            accessToken,
            cancellationToken);

        return
        [
            .. (dto.Changes ?? [])
            .Where(change => change.Day is not null)
            .Select(change => new Substitution
            {
                Date = DateOnly.FromDateTime(change.Day!.Value.DateTime),
                FirstPeriod = PeriodText.TryParseFirstPeriod(change.Hours) ?? 0,
                Hours = change.Hours,
                ChangeType = change.ChangeType,
                Description = change.Description,
                Time = change.Time
            })
        ];
    }

    public async Task<IReadOnlyList<SchoolEvent>> GetMyEventsAsync(
        Uri schoolBaseUrl,
        string accessToken,
        DateOnly from,
        CancellationToken cancellationToken)
    {
        var date = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var dto = await GetJsonAsync<EventsDto>(
            schoolBaseUrl,
            $"api/3/events/my?from={date}",
            accessToken,
            cancellationToken);

        return
        [
            .. (dto.Events ?? [])
            .Where(schoolEvent => !string.IsNullOrWhiteSpace(schoolEvent.Id))
            .Select(MapEvent)
        ];
    }

    private async Task<BakalariLoginResult> LoginCoreAsync(
        Uri schoolBaseUrl,
        FormUrlEncodedContent form,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(schoolBaseUrl, LoginPath));
        request.Content = form;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var message = ParseError(body)
                          ?? $"Sign-in failed ({(int)response.StatusCode}).";
            _log.LogDebug("Bakaláři login failed with HTTP {Status}", (int)response.StatusCode);
            throw new BakalariAuthenticationException(message);
        }

        TokenResponseDto dto;
        try
        {
            dto = JsonSerializer.Deserialize<TokenResponseDto>(body, JsonOptions)
                  ?? throw new BakalariProtocolException("The login response was empty.");
        }
        catch (JsonException ex)
        {
            throw new BakalariProtocolException("The login response could not be read.", ex);
        }

        if (string.IsNullOrWhiteSpace(dto.AccessToken) || string.IsNullOrWhiteSpace(dto.RefreshToken))
        {
            throw new BakalariProtocolException("The login response did not contain both tokens.");
        }

        return new BakalariLoginResult
        {
            AccessToken = dto.AccessToken,
            RefreshToken = dto.RefreshToken,
            ExpiresIn = TimeSpan.FromSeconds(dto.ExpiresIn is > 0 ? dto.ExpiresIn.Value : 600),
            TokenType = string.IsNullOrWhiteSpace(dto.TokenType) ? "Bearer" : dto.TokenType,
            ApiVersion = dto.ApiVersion
        };
    }

    private async Task<T> GetJsonAsync<T>(
        Uri schoolBaseUrl,
        string relativePath,
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(schoolBaseUrl, relativePath));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var response = await SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new BakalariAuthenticationException("The school server rejected the access token.");
        }

        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            throw new BakalariApiException(
                ParseError(body) ?? $"The school server returned HTTP {status}.",
                status,
                isTransient: status is 408 or 429 or >= 500);
        }

        try
        {
            return JsonSerializer.Deserialize<T>(body, JsonOptions)
                   ?? throw new BakalariProtocolException("The school server returned an empty response.");
        }
        catch (JsonException ex)
        {
            throw new BakalariProtocolException("The school server returned an unexpected response.", ex);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new BakalariNetworkException("Could not reach the school server.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BakalariNetworkException("The school server did not respond in time.", ex);
        }
    }

    private static string? ParseError(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            var dto = JsonSerializer.Deserialize<ErrorDto>(body, JsonOptions);
            return dto?.ErrorDescription ?? dto?.Message ?? dto?.Error;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void MergeTimetable(
        TimetableDto dto,
        IDictionary<DateOnly, TimetableDay> days,
        IDictionary<int, TimetableHour> hours)
    {
        foreach (var hour in dto.Hours ?? [])
        {
            hours[hour.Id] = new TimetableHour
            {
                Id = hour.Id,
                Caption = hour.Caption,
                BeginTime = hour.BeginTime,
                EndTime = hour.EndTime
            };
        }

        var subjects = BuildLookup(dto.Subjects);
        var teachers = BuildLookup(dto.Teachers);
        var rooms = BuildLookup(dto.Rooms);
        var groups = BuildLookup(dto.Groups);

        foreach (var dayDto in dto.Days ?? [])
        {
            if (dayDto.Date is null)
            {
                continue;
            }

            var date = DateOnly.FromDateTime(dayDto.Date.Value.DateTime);
            var atoms = new List<TimetableAtom>();

            foreach (var atom in dayDto.Atoms ?? [])
            {
                subjects.TryGetValue(atom.SubjectId ?? string.Empty, out var subject);
                teachers.TryGetValue(atom.TeacherId ?? string.Empty, out var teacher);
                rooms.TryGetValue(atom.RoomId ?? string.Empty, out var room);

                var groupNames = (atom.GroupIds ?? [])
                    .Select(id => groups.TryGetValue(id, out var group) ? group.Abbrev ?? group.Name : null)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();

                atoms.Add(new TimetableAtom
                {
                    Id = atom.Id,
                    HourId = atom.HourId,
                    GroupIds = atom.GroupIds ?? [],
                    SubjectId = atom.SubjectId,
                    SubjectName = subject?.Name,
                    SubjectAbbrev = subject?.Abbrev,
                    TeacherId = atom.TeacherId,
                    TeacherName = teacher?.Name,
                    TeacherAbbrev = teacher?.Abbrev,
                    RoomId = atom.RoomId,
                    RoomName = room?.Name,
                    RoomAbbrev = room?.Abbrev,
                    GroupName = groupNames.Length == 0 ? null : string.Join(", ", groupNames),
                    Theme = atom.Theme,
                    Change = MapChange(atom.Change)
                });
            }

            days[date] = new TimetableDay
            {
                Date = date,
                UtcOffset = dayDto.Date.Value.Offset,
                DayOfWeek = dayDto.DayOfWeek,
                DayType = dayDto.DayType,
                Description = dayDto.DayDescription,
                Atoms = atoms
            };
        }
    }

    private static SchoolEvent MapEvent(EventDto dto) => new()
    {
        Id = dto.Id!,
        Title = string.IsNullOrWhiteSpace(dto.Title) ? "Event" : dto.Title.Trim(),
        Description = string.IsNullOrWhiteSpace(dto.Description) ? null : dto.Description,
        Times =
        [
            .. (dto.Times ?? [])
                .Where(time => time.StartTime is not null && time.EndTime is not null)
                .Select(time => new SchoolEventTime
                {
                    WholeDay = time.WholeDay,
                    StartsAt = time.StartTime!.Value,
                    EndsAt = time.EndTime!.Value
                })
        ],
        EventType = dto.EventType is null
            ? null
            : new SchoolEventType
            {
                Id = dto.EventType.Id,
                Abbrev = dto.EventType.Abbrev,
                Name = dto.EventType.Name
            },
        Classes = MapEntities(dto.Classes),
        Teachers = MapEntities(dto.Teachers),
        Rooms = MapEntities(dto.Rooms),
        Students = MapEntities(dto.Students),
        Note = string.IsNullOrWhiteSpace(dto.Note) ? null : dto.Note,
        ChangedAt = ParseOptionalTimestamp(dto.DateChanged)
    };

    private static DateTimeOffset? ParseOptionalTimestamp(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.RoundtripKind, out var parsed)
            && parsed.Year > 1)
        {
            return parsed;
        }

        return null;
    }

    private static IReadOnlyList<SchoolEventEntity> MapEntities(IEnumerable<LookupDto>? items) =>
    [
        .. (items ?? [])
            .Select(item => new SchoolEventEntity
            {
                Id = item.Id,
                Abbrev = item.Abbrev,
                Name = item.Name
            })
    ];

    private static TimetableChange? MapChange(ChangeDto? dto) => dto is null
        ? null
        : new TimetableChange
        {
            ChangeType = dto.ChangeType,
            Description = dto.Description,
            Hours = dto.Hours,
            Time = dto.Time,
            Day = dto.Day is { } day ? DateOnly.FromDateTime(day.DateTime) : null,
            Subject = dto.ChangeSubject,
            TypeName = dto.TypeName,
            TypeAbbrev = dto.TypeAbbrev
        };

    private static Dictionary<string, LookupDto> BuildLookup(IEnumerable<LookupDto>? items)
    {
        var lookup = new Dictionary<string, LookupDto>(StringComparer.Ordinal);
        foreach (var item in items ?? [])
        {
            if (!string.IsNullOrEmpty(item.Id))
            {
                lookup[item.Id] = item;
            }
        }

        return lookup;
    }

    private static TimetableSnapshot BuildSnapshot(
        Dictionary<DateOnly, TimetableDay> days,
        Dictionary<int, TimetableHour> hours,
        DateOnly from,
        DateOnly to) => new()
    {
        Days =
        [
            .. days.Values
                .Where(day => day.Date >= from && day.Date <= to)
                .OrderBy(day => day.Date)
        ],
        Hours = [.. hours.Values.OrderBy(hour => hour.Id)],
        RetrievedAtUtc = DateTimeOffset.UtcNow
    };

    private static IEnumerable<DateOnly> EnumerateWeekStarts(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            yield break;
        }

        var start = StartOfWeek(from);
        var last = StartOfWeek(to);
        while (start <= last)
        {
            yield return start;
            start = start.AddDays(7);
        }
    }

    private static DateOnly StartOfWeek(DateOnly date)
        => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
}
