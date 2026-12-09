using Ciron.Shield.Qr;
using Ciron.UI.Resources;

namespace Ciron.UI.ViewModels;

/// <summary>Verdict screen of the link and QR detector (RF-QR-03): level, clean address and reasons.</summary>
public sealed class LinkCheckViewModel
{
    public LinkCheckViewModel(LinkVerdict verdict)
    {
        Verdict = verdict;
        Reasons = verdict.Reasons.Count == 0
            ? [Strings.Link_NothingFound]
            : [.. verdict.Reasons.Select(r => r.Message)];
    }

    public LinkVerdict Verdict { get; }

    public string TitleText => Strings.Link_Title;

    public string LevelText => Verdict.Level switch
    {
        LinkVerdictLevel.Safe => Strings.Link_Safe,
        LinkVerdictLevel.Suspicious => Strings.Link_Suspicious,
        _ => Strings.Link_Dangerous,
    };

    /// <summary>Shape, not only colour, tells the level apart (RNF-USA-03).</summary>
    public string LevelGlyph => Verdict.Level switch
    {
        LinkVerdictLevel.Safe => "\u2714",
        LinkVerdictLevel.Suspicious => "\u26A0",
        _ => "\u2716",
    };

    public string OriginalLabel => Strings.Link_OriginalLabel;

    public string OriginalText => Verdict.Original;

    public string CleanLabel => Strings.Link_CleanLabel;

    public string CleanText => Verdict.CleanUri?.AbsoluteUri ?? Strings.Link_Blocked;

    public bool HasCleanAddress => Verdict.CleanUri is not null;

    public IReadOnlyList<string> Reasons { get; }

    public bool CanOpen => Verdict.CanOpen;

    public string OpenText => Verdict.Level == LinkVerdictLevel.Safe ? Strings.Link_Open : Strings.Link_OpenAnyway;

    public string CancelText => Strings.Link_Cancel;

    public string LocalNote => Strings.Link_LocalNote;
}
