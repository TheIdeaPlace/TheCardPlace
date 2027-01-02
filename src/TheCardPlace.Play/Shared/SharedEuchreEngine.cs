using TheCardPlace.Core;
using TheCardPlace.Euchre;

namespace TheCardPlace.Play.Shared;

/// <summary>What a new game of euchre keeps from the one before it.</summary>
/// <param name="GamesWon">For each side.</param>
/// <param name="GameNumber">The number the new game has.</param>
/// <param name="Dealer">Who dealt last, so the deal moves on; null to draw the dealer again.</param>
public sealed record EuchreMatch(IReadOnlyList<int> GamesWon, int GameNumber, int? Dealer);

/// <summary>
/// Euchre run by the shared rules in web/euchre/js. A few things in the state are left empty
/// because nothing on Windows shows them: the bidding so far, the cards of earlier hands, and the
/// one-line summary of a hand, which is in the log.
/// </summary>
public sealed class SharedEuchreEngine(int viewer, Func<double>? random = null)
    : SharedEngine<EuchreState, EuchreAction>("euchre", viewer, random)
{
    private const string SuitLetters = "CDHS";

    public EuchreState CreateTable(EuchreConfig config, EuchreMatch? match = null)
    {
        var state = Open(new EuchreState { Config = config }, new
        {
            config.Names,
            config.PointsToWin,
            config.StickTheDealer,
            config.AllowAlone,
            Difficulty = Skill(config.Difficulty),
            Match = match is null ? null : new { match.GamesWon, match.GameNumber, Dealer = match.Dealer ?? -1 },
        });
        state.Log.Add(EventKind.Info, Say("opening"), Viewer, audience: Viewer);
        return state;
    }

    /// <inheritdoc cref="SharedEngine{TState, TAction}.Rehearse"/>
    public static void WarmUp()
    {
        var engine = new SharedEuchreEngine(viewer: 0);
        engine.Rehearse(engine.CreateTable(new EuchreConfig()), new EuchreAction.Start());
    }

    /// <summary>How well the computer plays, from its next move on.</summary>
    public void SetDifficulty(Difficulty difficulty) => Configure(new { Difficulty = Skill(difficulty) });

    private static string Skill(Difficulty d) => d.ToString().ToLowerInvariant();

    public override int Seats(EuchreState state) => state.Players.Count;
    public override Occupant OccupantOf(EuchreState state, int seat) => state.Players[seat].Occupant;
    public override EventLog Log(EuchreState state) => state.Log;

    /// The pace is waited before a computer's card. A computer's bid or discard is one short
    /// sentence, and goes through at once.
    public override bool PausesBefore(EuchreState state, EuchreAction action) => action is EuchreAction.Play;

    protected override EventKind KindOf(string kind) => kind switch
    {
        // Told to one seat: its cards, what it took and what it put back.
        "hand" => EventKind.You,
        "result" => EventKind.Hand,
        _ => base.KindOf(kind),
    };

    protected override WireAction Write(EuchreAction action) => action switch
    {
        EuchreAction.Start => new("start"),
        EuchreAction.NextHand => new("nextHand"),
        EuchreAction.OrderUp o => new("order", Alone: o.Alone),
        EuchreAction.Pass => new("pass"),
        EuchreAction.CallSuit c => new("call", Suit: SuitLetters[(int)c.Suit].ToString(), Alone: c.Alone),
        EuchreAction.Discard d => new("discard", Card: d.Card.Id),
        EuchreAction.Play p => new("play", Card: p.Card.Id),
        _ => new("unknown"),
    };

    protected override EuchreAction? Read(WireAction action) => action switch
    {
        { Type: "order" } => new EuchreAction.OrderUp(action.Alone ?? false),
        { Type: "pass" } => new EuchreAction.Pass(),
        { Type: "call", Suit: { } suit } => new EuchreAction.CallSuit(SuitOf(suit)!.Value, action.Alone ?? false),
        { Type: "discard", Card: { } card } => new EuchreAction.Discard(CardOf(card)),
        { Type: "play", Card: { } card } => new EuchreAction.Play(CardOf(card)),
        _ => null,
    };

    protected override void Fill(EuchreState state, int seat)
    {
        var v = See<View>(seat);
        // The JavaScript stays at handOver when somebody has won, and says so beside it.
        state.Phase = v.GameOver ? EuchrePhase.GameOver : Enum.Parse<EuchrePhase>(v.Phase, ignoreCase: true);
        state.Players = v.Players.Select(p => new EuchrePlayer
        {
            Index = p.Index,
            Name = p.Name,
            Occupant = p.Occupant == "human" ? Occupant.Human : Occupant.Bot,
            Hand = p.Hand.Select(CardOf).ToList(),
            TricksWon = p.TricksWon,
        }).ToList();
        state.Scores = v.Scores;
        state.GamesWon = v.GamesWon;
        state.GameNumber = v.GameNumber;
        state.GameWinner = Seat(v.GameWinner);
        state.Dealer = Seat(v.Dealer);
        state.HandNumber = v.HandNumber;
        state.Turn = v.Turn;
        state.Leader = v.Leader;
        state.Trump = SuitOf(v.Trump);
        state.Maker = Seat(v.Maker);
        state.Alone = v.Alone;
        state.SittingOut = Seat(v.SittingOut);
        state.Upcard = v.Upcard is { } up ? CardOf(up) : null;
        state.UpcardStatus = Enum.Parse<EuchreUpcardStatus>(v.UpcardStatus, ignoreCase: true);
        state.DeniedSuit = SuitOf(v.DeniedSuit);
        state.Kitty = v.Kitty.Select(CardOf).ToList();
        state.Discard = v.Discard is { } back ? CardOf(back) : null;
        state.Trick = Plays(v.Trick);
        state.LastTrick = v.LastTrick is { } lt ? new EuchreTrick(lt.Number, Plays(lt.Plays), lt.Winner) : null;
        state.Played = v.Played.Select(CardOf).ToList();
        state.TrickLog = v.TrickLog.Select(t =>
            new EuchreTrick(t.Number, t.Plays.Select(p => new EuchrePlay(p.Player, CardOf(p.Card))).ToList(), t.Winner)).ToList();
        state.Dealt = v.Dealt is { } d
            ? new EuchreDeal(d.Hands.Select(h => h.Select(CardOf).ToList()).ToList(), CardOf(d.Upcard), d.Kitty.Select(CardOf).ToList())
            : null;
        state.Result = v.Result is { } r ? new EuchreResult
        {
            ThrownIn = r.ThrownIn,
            MakerTeam = r.MakerTeam,
            Made = r.Made,
            Euchred = r.Euchred,
            Alone = r.Alone,
            Trump = SuitOf(r.Trump),
            Maker = r.Maker,
            Deltas = r.Deltas,
            Label = r.Label,
            Scores = [.. v.Scores],
            GameOver = v.GameOver,
            GameWinner = state.GameWinner,
        } : null;
        Keep(state, v.HandsPlayed);
    }

    /// <summary>
    /// The view says how many hands are finished but not what was in them, so that it stays small
    /// enough to send after every move. Each is kept here as it ends.
    /// </summary>
    private static void Keep(EuchreState s, int handsPlayed)
    {
        if (s.Result is not { } result || s.History.Count >= handsPlayed) return;
        s.History.Add(new EuchreHandRecord
        {
            HandNumber = s.HandNumber,
            GameNumber = s.GameNumber,
            Dealer = s.Dealer ?? 0,
            Trump = s.Trump,
            Maker = s.Maker,
            Alone = s.Alone,
            SittingOut = s.SittingOut,
            Upcard = s.Upcard,
            TurnedDown = s.UpcardStatus == EuchreUpcardStatus.TurnedDown,
            Discard = s.Discard,
            TricksWon = s.Players.Select(p => p.TricksWon).ToList(),
            Result = result,
            Scores = [.. s.Scores],
        });
    }

    private static Suit? SuitOf(string? letter) => letter is null ? null : (Suit)SuitLetters.IndexOf(letter, StringComparison.Ordinal);

    private static List<EuchrePlay> Plays(List<WireEuchrePlay> plays) =>
        plays.Select(t => new EuchrePlay(t.Player, CardOf(t.Card))).ToList();

    private sealed record WireEuchrePlay(int Player, WireCard Card);
    private sealed record WireTrick(int Number, List<WireEuchrePlay> Plays, int Winner);
    private sealed record WireIdPlay(int Player, string Card);
    private sealed record WireLoggedTrick(int Number, List<WireIdPlay> Plays, int Winner);
    private sealed record WirePlayer(int Index, string Name, string Occupant, int TricksWon, List<WireCard> Hand);
    private sealed record WireDeal(List<List<string>> Hands, string Upcard, List<string> Kitty);
    private sealed record WireResult(bool ThrownIn, int? MakerTeam, int Made, bool Euchred, bool Alone, string? Trump,
        int? Maker, List<int> Deltas, string Label);
    private sealed record View(string Phase, bool GameOver, int GameWinner, List<WirePlayer> Players, List<int> Scores,
        List<int> GamesWon, int GameNumber, int Turn, int Leader, int Dealer, int HandNumber, string? Trump, int Maker,
        bool Alone, int SittingOut, string? DeniedSuit, WireCard? Upcard, string UpcardStatus, List<WireEuchrePlay> Trick,
        List<WireCard> Played, List<WireLoggedTrick> TrickLog, WireTrick? LastTrick, List<WireCard> Kitty, WireCard? Discard,
        WireDeal? Dealt, WireResult? Result, int HandsPlayed);
}
