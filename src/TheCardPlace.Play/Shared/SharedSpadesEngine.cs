using TheCardPlace.Core;
using TheCardPlace.Spades;

namespace TheCardPlace.Play.Shared;

/// <summary>Spades run by the shared rules in web/spades/js.</summary>
public sealed class SharedSpadesEngine(int viewer, Func<double>? random = null)
    : SharedEngine<SpadesState, SpadesAction>("spades", viewer, random)
{
    public SpadesState CreateTable(SpadesConfig config) => Open(new SpadesState { Config = config }, new
    {
        config.Names,
        config.PointsToWin,
        config.BagLimit,
        config.BagPenalty,
        config.NilValue,
        Difficulty = config.Difficulty.ToString().ToLowerInvariant(),
    });

    /// <inheritdoc cref="SharedEngine{TState, TAction}.Rehearse"/>
    public static void WarmUp()
    {
        var engine = new SharedSpadesEngine(viewer: 0);
        engine.Rehearse(engine.CreateTable(new SpadesConfig()), new SpadesAction.Start());
    }

    /// <summary>The bids the viewer may make now; 0 is nil. Empty when it isn't their turn to bid.</summary>
    public IReadOnlyList<int> LegalBids =>
        Ask(() => Legal.Bids.EnumerateArray().Select(b => b.GetInt32()).ToList(), []);

    public override int Seats(SpadesState state) => state.Players.Count;
    public override Occupant OccupantOf(SpadesState state, int seat) => state.Players[seat].Occupant;
    public override EventLog Log(SpadesState state) => state.Log;

    /// The pace is waited before a computer's card. A computer's bid is one short sentence, and
    /// goes through at once.
    public override bool PausesBefore(SpadesState state, SpadesAction action) => action is SpadesAction.Play;

    /// News of a nil is heard with the bids, and a bag penalty with the scores.
    protected override EventKind KindOf(string kind) => kind switch
    {
        "nil" => EventKind.Bid,
        "bags" => EventKind.Score,
        _ => base.KindOf(kind),
    };

    protected override WireAction Write(SpadesAction action) => action switch
    {
        SpadesAction.Start => new("start"),
        SpadesAction.NextHand => new("nextHand"),
        SpadesAction.Bid b => new("bid", Bid: b.Tricks),
        SpadesAction.Play p => new("play", Card: p.Card.Id),
        _ => new("unknown"),
    };

    protected override SpadesAction? Read(WireAction action) => action switch
    {
        { Type: "bid", Bid: { } tricks } => new SpadesAction.Bid(tricks),
        { Type: "play", Card: { } card } => new SpadesAction.Play(CardOf(card)),
        _ => null,
    };

    protected override void Fill(SpadesState state, int seat)
    {
        var v = See<View>(seat);
        state.Phase = Enum.Parse<SpadesPhase>(v.Phase, ignoreCase: true);
        state.Players = v.Players.Select(p => new SpadesPlayer
        {
            Index = p.Index,
            Name = p.Name,
            Occupant = p.Occupant == "human" ? Occupant.Human : Occupant.Bot,
            Hand = p.Hand.Select(CardOf).ToList(),
            Bid = p.Bid,
            Tricks = p.Tricks,
        }).ToList();
        state.Dealer = Seat(v.Dealer);
        state.DealNumber = v.DealNumber;
        state.Turn = v.Turn;
        state.Leader = v.Leader;
        state.Trick = Plays(v.Trick);
        state.TricksPlayed = v.TricksPlayed;
        state.SpadesBroken = v.SpadesBroken;
        state.LastTrick = v.LastTrick is { } lt ? new SpadesCompletedTrick { Cards = Plays(lt.Cards), Winner = lt.Winner } : null;
        state.PlayedThisHand = v.Played.Select(CardOf).ToList();
        state.Scores = v.Scores;
        state.Bags = v.Bags;
        state.History = v.History;
        state.Winner = Seat(v.Winner);
    }

    private static List<SpadesPlay> Plays(List<WirePlay> plays) =>
        plays.Select(t => new SpadesPlay(t.Seat, CardOf(t.Card))).ToList();

    private sealed record WireTrick(List<WirePlay> Cards, int Winner);
    private sealed record WirePlayer(int Index, string Name, string Occupant, int? Bid, int Tricks, List<WireCard> Hand);
    private sealed record View(string Phase, List<WirePlayer> Players, int Turn, int Leader, int Dealer, int DealNumber,
        List<WirePlay> Trick, int TricksPlayed, bool SpadesBroken, WireTrick? LastTrick, List<WireCard> Played,
        List<int> Scores, List<int> Bags, List<SpadesHandRecord> History, int Winner);
}
