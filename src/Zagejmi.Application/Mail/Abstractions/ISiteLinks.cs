namespace Zagejmi.Application.Mail.Abstractions;

/// <summary>
///     Builds absolute links to the site for emails.
/// </summary>
public interface ISiteLinks
{
    /// <summary>
    ///     Gets the public address of a page.
    /// </summary>
    /// <param name="path">The path, starting with a slash.</param>
    /// <returns>For example "https://zagejmi.cz/orders".</returns>
    string To(string path);
}
