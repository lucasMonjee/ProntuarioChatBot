namespace ProntuarioChatBot.Application.Dtos;

public sealed record ConfirmationDto(Guid Id, string Description);

public sealed record ChatMessageDto(
    Guid Id, string Role, string Content, IReadOnlyList<string> Sources, string Time, ConfirmationDto? Confirmation);

public sealed record ChatListItem(Guid Id, string Title, ChatKind Kind, Guid? PatientId, string? PatientName, DateTime UpdatedAt);

public sealed record PatientContext(Guid Id, string Name, string? Age, string? Phone, int Appointments, DateTime? LastAppointment, string? AnamnesisStatus);

public sealed record ChatView(
    AiChat Chat, PatientContext? Patient, IReadOnlyList<ChatMessageDto> Messages, IReadOnlyList<ChatListItem> Analyses);

public sealed record SendResult(bool Ok, string? Error, IReadOnlyList<ChatMessageDto> Messages)
{
    public static SendResult Fail(string error) => new(false, error, []);
}
