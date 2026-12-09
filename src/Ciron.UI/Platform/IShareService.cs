namespace Ciron.UI.Platform;

/// <summary>Hands a text (an address) to the system's share sheet. Implemented by each platform.</summary>
public interface IShareService
{
    Task ShareTextAsync(string text);
}
