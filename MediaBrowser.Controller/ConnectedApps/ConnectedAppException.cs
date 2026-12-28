using System;
using MediaBrowser.Model.ConnectedApps;

namespace MediaBrowser.Controller.ConnectedApps;

/// <summary>
/// A connected app could not do what was asked.
/// </summary>
public class ConnectedAppException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectedAppException"/> class.
    /// </summary>
    /// <param name="state">What is wrong.</param>
    /// <param name="message">What the app said.</param>
    /// <param name="innerException">The error behind it.</param>
    public ConnectedAppException(ConnectedAppState state, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        State = state;
    }

    /// <summary>
    /// Gets what is wrong.
    /// </summary>
    public ConnectedAppState State { get; }
}
