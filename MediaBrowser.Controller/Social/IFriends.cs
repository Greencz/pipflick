using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MediaBrowser.Model.Social;

namespace MediaBrowser.Controller.Social;

/// <summary>
/// Knows who is friends with whom.
/// </summary>
public interface IFriends
{
    /// <summary>
    /// Gets everybody else on the server and whether they are friends.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>The people, those who wait for an answer first and then friends.</returns>
    IReadOnlyList<PersonDto> GetPeople(Guid userId);

    /// <summary>
    /// Gets the friends of somebody.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>Their ids.</returns>
    IReadOnlySet<Guid> GetFriendIds(Guid userId);

    /// <summary>
    /// Asks somebody to be friends, or says yes when they asked first.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="otherId">The other person.</param>
    /// <returns>Whether there is such a person.</returns>
    Task<bool> AddAsync(Guid userId, Guid otherId);

    /// <summary>
    /// Ends it, says no, or takes back the question.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="otherId">The other person.</param>
    /// <returns>Whether there was anything to end.</returns>
    Task<bool> RemoveAsync(Guid userId, Guid otherId);
}
