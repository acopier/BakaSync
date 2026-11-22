using System.Text.Json.Serialization;

namespace BakaSync.Infrastructure.Api;

internal sealed class TokenResponseDto
{
    [JsonPropertyName("access_token")] public string? AccessToken { get; set; }

    [JsonPropertyName("refresh_token")] public string? RefreshToken { get; set; }

    [JsonPropertyName("expires_in")] public int? ExpiresIn { get; set; }

    [JsonPropertyName("token_type")] public string? TokenType { get; set; }

    [JsonPropertyName("bak:ApiVersion")] public string? ApiVersion { get; set; }
}

internal sealed class ErrorDto
{
    [JsonPropertyName("error")] public string? Error { get; set; }

    [JsonPropertyName("error_description")]
    public string? ErrorDescription { get; set; }

    [JsonPropertyName("Message")] public string? Message { get; set; }
}

internal sealed class UserDto
{
    public string? UserUid { get; set; }
    public string? FullName { get; set; }
    public ClassDto? Class { get; set; }
    public string? SchoolOrganizationName { get; set; }
    public string? UserType { get; set; }
}

internal sealed class ClassDto
{
    public string? Id { get; set; }
    public string? Abbrev { get; set; }
    public string? Name { get; set; }
}

internal sealed class TimetableDto
{
    public List<HourDto>? Hours { get; set; }
    public List<DayDto>? Days { get; set; }
    public List<LookupDto>? Subjects { get; set; }
    public List<LookupDto>? Teachers { get; set; }
    public List<LookupDto>? Rooms { get; set; }
    public List<LookupDto>? Groups { get; set; }
}

internal sealed class HourDto
{
    public int Id { get; set; }
    public string? Caption { get; set; }
    public string? BeginTime { get; set; }
    public string? EndTime { get; set; }
}

internal sealed class DayDto
{
    public DateTimeOffset? Date { get; set; }
    public int DayOfWeek { get; set; }
    public string? DayDescription { get; set; }
    public string? DayType { get; set; }
    public List<AtomDto>? Atoms { get; set; }
}

internal sealed class AtomDto
{
    public string? Id { get; set; }
    public int HourId { get; set; }
    public List<string>? GroupIds { get; set; }
    public string? SubjectId { get; set; }
    public string? TeacherId { get; set; }
    public string? RoomId { get; set; }
    public string? Theme { get; set; }
    public ChangeDto? Change { get; set; }
}

internal sealed class ChangeDto
{
    public string? ChangeType { get; set; }
    public string? Description { get; set; }
    public string? Hours { get; set; }
    public string? Time { get; set; }
    public DateTimeOffset? Day { get; set; }
    public string? ChangeSubject { get; set; }
    public string? TypeName { get; set; }
    public string? TypeAbbrev { get; set; }
}

internal sealed class LookupDto
{
    public string? Id { get; set; }
    public string? Abbrev { get; set; }
    public string? Name { get; set; }
    public string? ClassId { get; set; }
}

internal sealed class SubstitutionsDto
{
    public DateTimeOffset? From { get; set; }
    public DateTimeOffset? To { get; set; }
    public List<ChangeDto>? Changes { get; set; }
}

internal sealed class EventsDto
{
    public List<EventDto>? Events { get; set; }
}

internal sealed class EventDto
{
    public string? Id { get; set; }
    public string? Title { get; set; }
    public string? Description { get; set; }
    public List<EventTimeDto>? Times { get; set; }
    public LookupDto? EventType { get; set; }
    public List<LookupDto>? Classes { get; set; }
    public List<LookupDto>? Teachers { get; set; }
    public List<LookupDto>? Rooms { get; set; }
    public List<LookupDto>? Students { get; set; }
    public string? Note { get; set; }
    public DateTimeOffset? DateChanged { get; set; }
}

internal sealed class EventTimeDto
{
    public bool WholeDay { get; set; }
    public DateTimeOffset? StartTime { get; set; }
    public DateTimeOffset? EndTime { get; set; }
}
