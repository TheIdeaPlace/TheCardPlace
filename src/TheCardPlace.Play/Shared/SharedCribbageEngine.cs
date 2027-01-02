using TheCardPlace.Core;
using TheCardPlace.Cribbage;

namespace TheCardPlace.Play.Shared;

/// <summary>What a new game of cribbage keeps from the one before it. The deal is always cut for.</summary>
/// <param name="GamesWon">For each player.</param>
/// <param name="GameNumber">The number the new game has.</param>
public sealed record CribbageMatch(IReadOnlyList<int> GamesWon, int GameNumber);

/// <summary>
/// Cribbage run by the shared rules in web/cribbage-multiplayer/js. A few things in the state are
/// left empty because nothing on Windows shows them: the undealt cards, the deal, the parts of each
/// count, which are in the log, and the cards of earlier hands.
/// </summary>
public sealed class SharedCribbageEngine(int viewer, Func<double>? random = null)
    : SharedEngine<CribbageState, CribbageAction>("cribbage-multiplayer", viewer, random)
{
    public CribbageState CreateTable(CribbageConfig config, CribbageMatch? match = null) =>
        Open(new CribbageState { Config = config }, new
        {
            config.Names,
            config.TargetScore,
            Difficulty = Skill(config.Difficulty),
            Match = match,
        });

    /// <inheritdoc cref="SharedEngine{TState, TAction}.Rehearse"/>
    public static void WarmUp()
    {
        var engine = new SharedCribbageEngine(viewer: 0);
        engine.Rehearse(engine.CreateTable(new CribbageConfig()), new CribbageAction.Start());
    }

    /// <summary>The computer's skill, from its next move on, and the target, from the next game.</summary>
    public void Set(Difficulty difficulty, int target) =>
        Configure(new { Difficulty = Skill(difficulty), TargetScore = target });

    private static string Skill(Difficulty d) => d.ToString().ToLowerInvariant();

    public override int Seats(CribbageState state) => state.Players.Count;
    public override Occupant OccupantOf(CribbageState state, int seat) => state.Players[seat].Occupant;
    public override EventLog Log(CribbageState state) => state.Log;

    /// The pace is waited before a card, a go, or a step of the count. The throw and the cut
    /// happen at once, as they would at a table.
    public override bool PausesBefore(CribbageState state, CribbageAction action) =>
        state.Phase is CribbagePhase.Play or CribbagePhase.Count;

    protected override EventKind KindOf(string kind) => kind switch
    {
        // The cut for deal and the starter.
        "cut" => EventKind.Deal,
        // Told to one seat: its cards, and what it threw.
        "hand" => EventKind.You,
        "result" => EventKind.Game,
        // The accounting check found something wrong.
        "error" => EventKind.Info,
        _ => base.KindOf(kind),
    };

    protected override WireAction Write(CribbageAction action) => action switch
    {
        CribbageAction.Start => new("start"),
        CribbageAction.Cut => new("cut"),
        CribbageAction.Discard d => new("discard", Cards: d.Cards.Select(c => c.Id).ToList()),
        CribbageAction.Play p => new("play", Card: p.Card.Id),
        CribbageAction.Go => new("go"),
        CribbageAction.Next => new("next"),
        CribbageAction.NextHand => new("nextHand"),
        _ => new("unknown"),
    };

    protected override CribbageAction? Read(WireAction action) => action switch
    {
        { Type: "cut" } => new CribbageAction.Cut(),
        { Type: "discard", Cards: { } cards } => new CribbageAction.Discard(cards.Select(CardOf).ToList()),
        { Type: "play", Card: { } card } => new CribbageAction.Play(CardOf(card)),
        { Type: "go" } => new CribbageAction.Go(),
        { Type: "next" } => new CribbageAction.Next(),
        _ => null,
    };

    protected override void Fill(CribbageState state, int seat)
    {
        var v = See<View>(seat);
        state.Phase = Enum.Parse<CribbagePhase>(v.Phase, ignoreCase: true);
        state.Players = v.Players.Select(p => new CribbagePlayer
        {
            Index = p.Index,
            Name = p.Name,
            Occupant = p.Occupant == "human" ? Occupant.Human : Occupant.Bot,
            Hand = p.Hand.Select(CardOf).ToList(),
            Kept = p.Kept.Select(CardOf).ToList(),
            Played = p.Played.Select(CardOf).ToList(),
            Score = p.Score,
        }).ToList();
        // What this game is played to, which the setting may no longer be.
        state.Config.TargetScore = v.Target;
        state.GamesWon = v.GamesWon;
        state.GameNumber = v.GameNumber;
        state.IsGameOver = v.GameOver;
        state.GameWinner = Seat(v.GameWinner);
        state.Dealer = Seat(v.Dealer);
        state.HandNumber = v.HandNumber;
        state.Turn = v.Turn;
        state.CutForDeal = v.CutForDeal is { } cut ? new CribbageCut(cut.Cuts.Select(CardOf).ToList(), cut.Tie) : null;
        // Until it is counted, the crib is the right number of blank cards, to its owner as well.
        state.Crib = v.Crib.Count > 0 ? v.Crib.Select(CardOf).ToList() : Enumerable.Repeat(default(Card), v.CribCount).ToList();
        // That a seat has thrown is seen by everybody. What it threw is not.
        state.Discarded = v.Players.Select(p => !p.HasDiscarded ? null
            : v.Discarded[p.Index]?.Select(CardOf).ToList() ?? [default, default]).ToList();
        state.Starter = v.Starter is { } starter ? CardOf(starter) : null;
        state.Pile = v.Pile.Select(p => new CribbagePilePlay(p.Player, CardOf(p.Card))).ToList();
        state.RunStart = v.RunStart;
        state.Count = v.Count;
        state.GoSaid = v.GoSaid;
        state.LastPlayer = Seat(v.LastPlayer);
        state.CountStage = v.CountStage;
        state.CountResults = v.CountResults.Select(c => new CribbageCountResult(c.Who,
            c.Kind == "crib" ? CribbageCountKind.Crib : CribbageCountKind.Hand, new ScoreBreakdown([], c.Result.Total))).ToList();
        state.Result = v.Result is { } r ? new CribbageHandResult(r.GameOver, r.Winner, r.Scores, r.Skunk switch
        {
            null => null,
            "skunk" => CribbageSkunk.Skunk,
            _ => CribbageSkunk.DoubleSkunk,
        }, state.CountResults) : null;
        Keep(state, v.HandsPlayed);
    }

    /// <summary>
    /// The view says how many hands are finished but not what was in them, so that it stays small
    /// enough to send after every move. Each is kept here as it ends.
    /// </summary>
    private static void Keep(CribbageState s, int handsPlayed)
    {
        if (s.Result is not { } result || s.History.Count >= handsPlayed) return;
        s.History.Add(new CribbageHandRecord
        {
            HandNumber = s.HandNumber,
            GameNumber = s.GameNumber,
            // The deal has already passed to the other player.
            Dealer = CribbageGame.Other(s.Dealer ?? 0),
            Starter = s.Starter,
            Scores = [.. result.Scores],
            Result = result,
        });
    }

    private sealed record WirePile(int Player, WireCard Card);
    private sealed record WireCut(List<string> Cuts, bool Tie);
    private sealed record WireTotal(int Total);
    private sealed record WireCount(int Who, string Kind, WireTotal Result);
    private sealed record WireResult(bool GameOver, int? Winner, List<int> Scores, string? Skunk);
    private sealed record WirePlayer(int Index, string Name, string Occupant, int Score, List<WireCard> Played,
        List<WireCard> Hand, List<WireCard> Kept, bool HasDiscarded);
    private sealed record View(string Phase, List<WirePlayer> Players, int Target, List<int> GamesWon, int GameNumber,
        bool GameOver, int GameWinner, int Turn, int Dealer, int HandNumber, WireCut? CutForDeal, WireCard? Starter,
        List<WirePile> Pile, int RunStart, int Count, List<bool> GoSaid, int LastPlayer, int CountStage,
        List<WireCount> CountResults, int CribCount, List<WireCard> Crib, List<List<string>?> Discarded, int HandsPlayed,
        WireResult? Result);
}
