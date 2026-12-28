using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using MediaBrowser.Model.Social;

namespace MediaBrowser.Controller.Social;

/// <summary>
/// Lists of films and series that people make, alone or with friends.
/// </summary>
public interface ISavedLists
{
    /// <summary>
    /// Gets the lists somebody sees.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <returns>The lists, the one that was filled last first.</returns>
    Task<IReadOnlyList<SavedListDto>> GetAsync(Guid userId);

    /// <summary>
    /// Makes a list.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="name">The name, or null to call it after the people in it.</param>
    /// <param name="friendIds">Friends who see and fill it too.</param>
    /// <returns>The list.</returns>
    Task<SavedListDto> CreateAsync(Guid userId, string? name, IReadOnlyCollection<Guid> friendIds);

    /// <summary>
    /// Changes the name and the people. Only for whoever made it.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="listId">The list.</param>
    /// <param name="name">The name, or null to call it after the people in it.</param>
    /// <param name="friendIds">Everybody else who should see it.</param>
    /// <returns>Whether the user has made such a list.</returns>
    Task<bool> UpdateAsync(Guid userId, Guid listId, string? name, IReadOnlyCollection<Guid> friendIds);

    /// <summary>
    /// Deletes a list for everybody, or only leaves it when somebody else made it.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="listId">The list.</param>
    /// <returns>Whether the user sees such a list.</returns>
    Task<bool> DeleteAsync(Guid userId, Guid listId);

    /// <summary>
    /// Saves something to a list.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="listId">The list.</param>
    /// <param name="itemId">The film or series.</param>
    /// <returns>Whether the user sees both.</returns>
    Task<bool> AddItemAsync(Guid userId, Guid listId, Guid itemId);

    /// <summary>
    /// Takes something out of a list.
    /// </summary>
    /// <param name="userId">The user.</param>
    /// <param name="listId">The list.</param>
    /// <param name="itemId">The film or series.</param>
    /// <returns>Whether the user sees such a list.</returns>
    Task<bool> RemoveItemAsync(Guid userId, Guid listId, Guid itemId);
}
