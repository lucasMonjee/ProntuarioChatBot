using ProntuarioChatBot.Application.Common;
using ProntuarioChatBot.Domain;
using ProntuarioChatBot.Application.Dtos;

namespace ProntuarioChatBot.Web.ViewModels;

public sealed record UserListViewModel(UserQuery Query, PagedResult<UserListItem> Page);

public sealed record UserDetailsViewModel(AppUser User, IReadOnlyList<Permission> Permissions, bool IsSelf);
