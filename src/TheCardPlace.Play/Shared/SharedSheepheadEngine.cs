using TheCardPlace.Core;
using TheCardPlace.Sheephead;

namespace TheCardPlace.Play.Shared;

/// <summary>
/// Sheephead run by the shared rules in web/sheephead-multiplayer/js. The state holds what the
/// viewer may know: the sides once they are public (or the viewer's own hand gives them away), and
/// what was buried for the picker alone. Of earlier hands it keeps only what the Hands played table
/// shows.
/// </summary>
public sealed class SharedSheepheadEngine(int viewer, Func<double>? random = null)
    : SharedEngine<SheepheadState, SheepheadAction>("sheephead-multiplayer", viewer, random)
{
    public SheepheadState CreateTable(SheepheadConfig config)
    {
        // Settles the number of seats and fills in any name that is missing.
        var settled = SheepheadGame.CreateGame(config).Config;
        return Open(new SheepheadState { Config = settled }, new
        {
            settled.Names,
            NumPlayers = settled.Players,
            AllPass = settled.AllPass.ToString().ToLowerInvariant(),
            settled.BlackQueenDoubler,
            settled.RedQueenDoubler,
            settled.RedealDoubler,
            Difficulty = Skill(settled.Difficulty),
        });
    }

    /// <inheritdoc cref="SharedEngine{TState, TAction}.Rehearse"/>
    public static void WarmUp()
    {
        var engine = new SharedSheepheadEngine(viewer: 0);
        engine.Rehearse(engine.CreateTable(new SheepheadConfig()), new SheepheadAction.Start());
    }

    /// <summary>How well the computer plays, from its next move on.</summary>
    public void SetDifficulty(Difficulty difficulty) => Configure(new { Difficulty = Skill(difficulty) });

    private static string Skill(Difficulty d) => d.ToString().ToLowerInvariant();

    public override int Seats(SheepheadState state) => state.Players.Count;
    public override Occupant OccupantOf(SheepheadState state, int seat) => state.Players[seat].Occupant;
    public override EventLog Log(SheepheadState state) => state.Log;

    /// The pace is waited before a computer's card. Picking, passing and burying are one short
    /// sentence each, and go through at once.
    public override bool PausesBefore(SheepheadState state, SheepheadAction action) => action is SheepheadAction.Play;

    protected override EventKind KindOf(string kind) => kind switch
    {
        "pass" or "bury" => EventKind.Pick,
        // The accounting check found something wrong.
        "error" => EventKind.Info,
        _ => base.KindOf(kind),
    };

    protected override WireAction Write(SheepheadAction action) => action switch
    {
        SheepheadAction.Start => new("start"),
        SheepheadAction.NextHand => new("nextHand"),
        SheepheadAction.Pick => new("pick"),
        SheepheadAction.Pass => new("pass"),
        SheepheadAction.Bury b => new("bury", Cards: b.Cards.Select(c => c.Id).ToList()),
        SheepheadAction.Play p => new("play", Card: p.Card.Id),
        _ => new("unknown"),
    };

    protected override SheepheadAction? Read(WireAction action) => action switch
    {
        { Type: "pick" } => new SheepheadAction.Pick(),
        { Type: "pass" } => new SheepheadAction.Pass(),
        { Type: "bury", Cards: { } cards } => new SheepheadAction.Bury(cards.Select(CardOf).ToList()),
        { Type: "play", Card: { } card } => new SheepheadAction.Play(CardOf(card)),
        _ => null,
    };

    protected override void Fill(SheepheadState state, int seat)
    {
        var v = See<View>(seat);
        state.Phase = Enum.Parse<SheepheadPhase>(v.Phase, ignoreCase: true);
        state.Players = v.Players.Select(p => new SheepheadPlayer
        {
            Index = p.Index,
            Name = p.Name,
            Occupant = p.Occupant == "human" ? Occupant.Human : Occupant.Bot,
            Hand = p.Hand.Select(CardOf).ToList(),
            TricksWon = p.TricksWon,
            Points = p.Points,
            Score = p.Score,
        }).ToList();
        state.Dealer = Seat(v.Dealer);
        state.HandNumber = v.HandNumber;
        state.Turn = v.Turn;
        state.Leader = v.Leader;
        state.PassCount = v.PassCount;
        state.IsLeaster = v.IsLeaster;
        state.Picker = Seat(v.Picker);
        state.PartnerRevealed = v.PartnerRevealed;
        // Left out of the view until this seat may know them.
        state.Alone = v.Alone ?? false;
        state.Partner = v.Partner is { } partner ? Seat(partner) : SecretPartner(state, seat);
        state.Blind = Enumerable.Repeat(default(Card), v.BlindCount).ToList();
        state.PickedUp = v.PickedUp.Select(CardOf).ToList();
        state.Buried = v.Buried.Select(CardOf).ToList();
        state.Trick = v.Trick.Select(t => new SheepheadPlay(t.Player, CardOf(t.Card))).ToList();
        state.Played = v.Played.Select(CardOf).ToList();
        state.TrickLog = v.TrickLog.Select(t =>
            new SheepheadTrick(t.Plays.Select(p => new SheepheadPlay(p.Player, CardOf(p.Card))).ToList(), t.Winner, t.Points, t.FromBlind)).ToList();
        state.LastTrick = state.TrickLog.Count > 0 ? state.TrickLog[^1] : null;
        state.PickLog = v.PickLog.Select(e => new SheepheadPickEntry(e.Player, e.Action == "pick")).ToList();
        state.RevealInfo = v.RevealInfo;
        state.Doublers = v.Doublers.Select(d =>
            new SheepheadDoubler(Enum.Parse<SheepheadDoublerKind>(d.Kind, ignoreCase: true), Seat(d.Player), d.Text)).ToList();
        state.RedealDoubler = v.RedealDoubler;
        state.NextHandDoubler = v.NextHandDoubler;
        state.Dealt = v.Dealt is { } dealt
            ? new SheepheadDeal(dealt.Hands.Select(h => h.Select(CardOf).ToList()).ToList(), dealt.Blind.Select(CardOf).ToList())
            : null;
        state.Result = v.Result is { } r
            ? new SheepheadResult(r.Leaster, r.PickerPts, r.OppPts, r.BuriedPts, r.PickerWins, r.Mult ?? 1, r.Factor, r.Label, r.Deltas, r.Winners, r.Summary)
            : null;
        Keep(state, v);
    }

    /// <summary>The viewer, when the jack of diamonds in their own hand makes them the partner.</summary>
    private static int? SecretPartner(SheepheadState s, int seat) =>
        s.Phase == SheepheadPhase.Play && s.Picker is { } picker && picker != seat && s.Spec.Partner
            && s.Players[seat].Hand.Contains(SheepheadGame.PartnerCard) ? seat : null;

    /// <summary>
    /// The view says how many hands are finished but not what was in them, so that it stays small
    /// enough to send after every move. Each is kept here as it ends.
    /// </summary>
    private static void Keep(SheepheadState s, View v)
    {
        if (s.Result is not { } result || s.Dealt is not { } dealt || s.History.Count >= v.HandsPlayed) return;
        var failedBefore = s.History.Count(h => h.Problems.Count > 0);
        s.History.Add(new SheepheadHandRecord(
            HandNumber: s.HandNumber,
            Dealer: s.Dealer ?? 0,
            Names: s.Players.Select(p => p.Name).ToList(),
            Dealt: dealt,
            PickLog: s.PickLog,
            Picker: s.Picker,
            Partner: s.Partner,
            Alone: s.Alone,
            IsLeaster: s.IsLeaster,
            Buried: s.Buried,
            BuriedPoints: SheepheadCards.SumPoints(s.Buried),
            BlindLeft: [],
            Reveal: s.RevealInfo,
            Tricks: s.TrickLog,
            Points: s.Players.Select(p => p.Points).ToList(),
            TricksWon: s.Players.Select(p => p.TricksWon).ToList(),
            Result: result,
            ScoresAfter: s.Players.Select(p => p.Score).ToList(),
            // What was wrong is in the log.
            Problems: v.HandsFailingAudit > failedBefore ? ["The hand does not add up."] : []));
    }

    private sealed record WireSheepheadPlay(int Player, WireCard Card);
    private sealed record WireIdPlay(int Player, string Card);
    private sealed record WireTrick(List<WireIdPlay> Plays, int Winner, int Points, int FromBlind);
    private sealed record WirePlayer(int Index, string Name, string Occupant, int TricksWon, int Points, int Score, List<WireCard> Hand);
    private sealed record WirePick(int Player, string Action);
    private sealed record WireDoubler(string Kind, int Player, string Text);
    private sealed record WireDeal(List<List<string>> Hands, List<string> Blind);
    private sealed record WireResult(bool Leaster, string Label, List<int> Winners, int PickerPts, int OppPts, int BuriedPts,
        bool PickerWins, int? Mult, int Factor, List<int> Deltas, string Summary);
    private sealed record View(string Phase, List<WirePlayer> Players, int Turn, int Leader, int Dealer, int HandNumber,
        int PassCount, bool IsLeaster, int Picker, bool PartnerRevealed, bool? Alone, int? Partner, int BlindCount,
        List<string> PickedUp, List<WireCard> Buried, List<WireSheepheadPlay> Trick, List<WireCard> Played, List<WireTrick> TrickLog,
        List<WirePick> PickLog, SheepheadReveal? RevealInfo, List<WireDoubler> Doublers, bool RedealDoubler, bool NextHandDoubler,
        WireDeal? Dealt, WireResult? Result, int HandsPlayed, int HandsFailingAudit);
}
