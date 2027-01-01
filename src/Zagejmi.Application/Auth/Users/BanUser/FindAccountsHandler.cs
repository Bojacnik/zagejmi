using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Zagejmi.Application.Abstractions;
using Zagejmi.Application.Auth.Users.Abstractions;
using Zagejmi.Application.Profiles.Abstractions;
using Zagejmi.Domain.Auth;
using Zagejmi.Shared;

namespace Zagejmi.Application.Auth.Users.BanUser;

/// <summary>
///     Looks for accounts.
/// </summary>
/// <param name="AdminId">The signed-in admin.</param>
/// <param name="Text">A whole user name, email or display name, or anything with a profile ID in it.</param>
public sealed record FindAccountsQuery(Guid AdminId, string? Text);

/// <summary>
///     Finds the accounts an admin may want to ban. A deleted account has no name any more; it is found by the address of
///     its profile.
/// </summary>
public sealed partial class FindAccountsHandler : IHandlerRequest<FindAccountsQuery, Result<IReadOnlyList<FoundAccount>>>
{
    private readonly IUserRepository userRepository;
    private readonly IProfileRepository profileRepository;
    private readonly BanRules rules;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FindAccountsHandler" /> class.
    /// </summary>
    /// <param name="userRepository">The user repository.</param>
    /// <param name="profileRepository">The profile repository.</param>
    /// <param name="rules">Who may ban whom.</param>
    public FindAccountsHandler(IUserRepository userRepository, IProfileRepository profileRepository, BanRules rules)
    {
        this.userRepository = userRepository;
        this.profileRepository = profileRepository;
        this.rules = rules;
    }

    /// <inheritdoc />
    public async Task<Result<IReadOnlyList<FoundAccount>>> Handle(
        FindAccountsQuery request,
        CancellationToken cancellationToken = default)
    {
        if (!await this.rules.IsAdminAsync(request.AdminId, cancellationToken))
        {
            return Result<IReadOnlyList<FoundAccount>>.Failure(BanRules.AdminRequired);
        }

        string text = request.Text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return Result<IReadOnlyList<FoundAccount>>.Success([]);
        }

        List<Guid> userIds = [];
        if (await this.userRepository.GetByUserNameOrEmailAsync(text, cancellationToken) is { } named)
        {
            userIds.Add(named.Id);
        }

        userIds.AddRange(await this.profileRepository.GetOwnersByDisplayNameAsync(text, cancellationToken));

        // The address of a page can hold more IDs; the profile comes last.
        if (ProfileId().Matches(text).LastOrDefault() is { } match
            && await this.profileRepository.GetOwnerUserIdAsync(Guid.Parse(match.Value), cancellationToken) is { } owner)
        {
            userIds.Add(owner);
        }

        List<FoundAccount> found = [];
        foreach (Guid userId in userIds.Distinct())
        {
            found.Add(FoundAccount.From(userId, await this.userRepository.GetByIdAsync(userId, cancellationToken)));
        }

        return Result<IReadOnlyList<FoundAccount>>.Success(found);
    }

    [GeneratedRegex("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProfileId();
}
