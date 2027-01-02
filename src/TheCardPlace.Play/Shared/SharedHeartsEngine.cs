using TheCardPlace.Core;
using TheCardPlace.Hearts;

namespace TheCardPlace.Play.Shared;

/// <summary>Hearts run by the shared rules in web/hearts/js.</summary>
public sealed class SharedHeartsEngine(int viewer, Func<double>? random = null)
    : SharedEngine<HeartsState, HeartsAction>("hearts", viewer, random)
{
    public HeartsState CreateTable(HeartsConfig config) => Open(new HeartsState { Config = config }, new
    {
        config.Names,
        config.PointsToWin,
        Difficulty = config.Difficulty.ToString().ToLowerInvariant(),
    }, Seated(config));

    /// A person in seat 0 and the computer in the rest, except where the config says.
    private static IEnumerable<Occupant>? Seated(HeartsConfig config) => config.Occupants is not { } who ? null
        : Enumerable.Range(0, HeartsGame.Seats).Select(i => i < who.Count ? who[i] : i == 0 ? Occupant.Human : Occupant.Bot);

    /// <inheritdoc cref="SharedEngine{TState, TAction}.Rehearse"/>
    public static void WarmUp()
    {
        var engine = new SharedHeartsEngine(viewer: 0);
        engine.Rehearse(engine.CreateTable(new HeartsConfig()), new HeartsAction.Start());
    }

    public override int Seats(HeartsState state) => state.Players.Count;
    public override Occupant OccupantOf(HeartsState state, int seat) => state.Players[seat].Occupant;
    public override EventLog Log(HeartsState state) => state.Log;

    /// The pace is waited before a computer's card. A computer's pass goes through at once.
    public override bool PausesBefore(HeartsState state, HeartsAction action) => action is HeartsAction.Play;

    /// <summary>The table as another seat sees it, for tests that play a remote seat.</summary>
    internal HeartsState SeenBy(int seat)
    {
        var state = new HeartsState();
        Fill(state, seat);
        return state;
    }

    protected override WireAction Write(HeartsAction action) => action switch
    {
        HeartsAction.Start => new("start"),
        HeartsAction.NextHand => new("nextHand"),
        HeartsAction.Pass p => new("pass", Cards: p.Cards.Select(c => c.Id).ToList()),
        HeartsAction.Play p => new("play", Card: p.Card.Id),
        _ => new("unknown"),
    };

    protected override HeartsAction? Read(WireAction action) => action switch
    {
        { Type: "pass", Cards: { } cards } => new HeartsAction.Pass(cards.Select(CardOf).ToList()),
        { Type: "play", Card: { } card } => new HeartsAction.Play(CardOf(card)),
        _ => null,
    };

    protected override void Fill(HeartsState state, int seat)
    {
        var v = See<View>(seat);
        state.Phase = Enum.Parse<HeartsPhase>(v.Phase, ignoreCase: true);
        state.Players = v.Players.Select(p => new HeartsPlayer
        {
            Index = p.Index,
            Name = p.Name,
            Occupant = p.Occupant == "human" ? Occupant.Human : Occupant.Bot,
            Hand = p.Hand.Select(CardOf).ToList(),
            Taken = p.Taken.Select(CardOf).ToList(),
            Score = p.Score,
            HandPoints = p.HandPoints,
        }).ToList();
        state.DealNumber = v.DealNumber;
        state.PassDirection = Direction(v.PassDir);
        // Who has passed is public. What they passed is not, so the lists are empty.
        state.Passing = v.PassedIn.Select(passed => passed ? new List<Card>() : null).ToList();
        state.Received = v.Players.Select(p => p.Index == seat ? v.Received?.Select(CardOf).ToList() : null).ToList();
        state.Turn = v.Turn;
        state.Leader = v.Leader;
        state.Trick = Plays(v.Trick);
        state.TricksPlayed = v.TricksPlayed;
        state.HeartsBroken = v.HeartsBroken;
        state.LastTrick = v.LastTrick is { } lt ? new HeartsLastTrick(Plays(lt.Cards), lt.Winner, lt.Points) : null;
        state.History = v.History.Select(h => new HeartsHandRecord
        {
            Deal = h.Deal,
            PassDirection = Direction(h.PassDir),
            Points = h.Points,
            Shooter = Seat(h.Shooter),
            Scores = h.Scores,
        }).ToList();
        state.Winner = Seat(v.Winner);
    }

    private static List<HeartsTrickPlay> Plays(List<WirePlay> plays) =>
        plays.Select(t => new HeartsTrickPlay(t.Seat, CardOf(t.Card))).ToList();

    private static HeartsPassDirection Direction(string s) => Enum.Parse<HeartsPassDirection>(s, ignoreCase: true);

    private sealed record WireTrick(List<WirePlay> Cards, int Winner, int Points);
    private sealed record WireHand(int Deal, string PassDir, List<int> Points, int Shooter, List<int> Scores);
    private sealed record WirePlayer(int Index, string Name, string Occupant, int Score, int HandPoints, List<WireCard> Hand, List<WireCard> Taken);
    private sealed record View(string Phase, List<WirePlayer> Players, int Turn, int Leader, int DealNumber, string PassDir,
        List<bool> PassedIn, List<WireCard>? Received, List<WirePlay> Trick, int TricksPlayed, bool HeartsBroken,
        WireTrick? LastTrick, List<WireHand> History, int Winner);
}
