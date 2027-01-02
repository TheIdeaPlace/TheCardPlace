using System.Text.Json;
using TheCardPlace.Play.Shared;
using TheCardPlace.Spades;

namespace TheCardPlace.Play.Tests;

/// <summary>
/// The shared rules against the C# ones they replace: the same cards, the same moves, and every
/// spoken line, review sentence, refusal and computer choice compared. Goes when the C# rules go.
/// </summary>
public class SharedSpadesTests
{
    private sealed class Seen
    {
        public bool MadeNil, FailedNil, Bags;
    }

    /// <summary>
    /// Every seat, half with the computer's choices and half with any legal bid and card. A bag
    /// limit of 2 makes penalties common, and a target of 1 ends the game early.
    /// </summary>
    [Fact]
    public void Whole_games_match_the_old_engine_word_for_word()
    {
        var seen = new Seen();
        var seed = 0;
        foreach (var anyLegal in new[] { false, true })
            foreach (var (target, bagLimit) in new[] { (1, 10), (250, 10), (250, 2), (500, 10) })
                for (var viewer = 0; viewer < 4; viewer++)
                    PlayBoth(++seed, viewer, target, bagLimit, anyLegal, seen);
        Assert.True(seen.MadeNil, "no nil came in, so its sentence was not compared");
        Assert.True(seen.FailedNil, "no nil went down, so its sentences were not compared");
        Assert.True(seen.Bags, "nobody filled the bag bin, so its sentence was not compared");
    }

    private static void PlayBoth(int seed, int viewer, int target, int bagLimit, bool anyLegal, Seen seen)
    {
        SpadesConfig Config() => new() { Names = ["Ann", "Bo", "Cy", "Di"], PointsToWin = target, BagLimit = bagLimit };
        var old = SpadesGame.CreateGame(Config());
        var oldRng = new RandomSource((ulong)seed);
        var shared = new SharedSpadesEngine(viewer,
            new SameDeal(new RandomSource((ulong)seed), SpadesCards.NewDeck(), "CDHS", SpadesGame.Seats).Next);
        var now = shared.CreateTable(Config());
        var rng = new RandomSource(1);
        var heard = 0;

        void Both(int seat, SpadesAction action)
        {
            var a = SpadesGame.ApplyAction(old, seat, action, oldRng);
            var b = shared.Apply(now, seat, action, rng);
            Assert.Equal(a, b);
        }

        void Compare()
        {
            var oldEvents = old.Log.EventsFor(viewer, 0);
            for (; heard < oldEvents.Count; heard++)
            {
                Assert.Equal(oldEvents[heard].Text, now.Log.Events[heard].Text);
                Assert.Equal(AnnouncementCategories.ForEvent(oldEvents[heard], viewer), AnnouncementCategories.ForEvent(now.Log.Events[heard], viewer));
            }
            Assert.Equal(heard, now.Log.Events.Count);

            Assert.Equal(SpadesReview.Status(old, viewer), shared.Say("status"));
            Assert.Equal(SpadesReview.Hand(old, viewer), shared.Say("hand"));
            Assert.Equal(SpadesReview.Trick(old), shared.Say("trick"));
            Assert.Equal(SpadesReview.LastTrick(old), shared.Say("lastTrick"));
            Assert.Equal(SpadesReview.Scores(old), shared.Say("scores"));
            Assert.Equal(SpadesReview.Contract(old, viewer), shared.Say("contract"));
            Assert.Equal(SpadesReview.CardsPlayed(old, viewer), shared.Say("cardsPlayed"));
            Assert.Equal(SpadesReview.PlayOrder(old), shared.Say("playOrder"));
            Assert.Equal(SpadesReview.WhoIsHere(old, viewer), shared.Say("who"));

            Assert.Equal(SpadesGame.SeatToAct(old), shared.SeatToAct(now));
            Assert.Equal(SpadesGame.CanDeal(old), shared.CanDeal);
            Assert.Equal(SpadesGame.LegalBids(old, viewer), shared.LegalBids);
            if (SpadesGame.SeatToAct(old) == viewer && old.Phase == SpadesPhase.Play)
                foreach (var c in old.Players[viewer].Hand) Assert.Equal(SpadesGame.WhyNot(old, viewer, c), shared.WhyNot(c));

            // What the screen draws, apart from what this seat may not see.
            Assert.Equal(Drawn(old), Drawn(now));
            for (var seat = 0; seat < 4; seat++)
                Assert.Equal(seat == viewer ? old.Players[seat].Hand : Enumerable.Repeat(default(Card), old.Players[seat].Hand.Count), now.Players[seat].Hand);
        }

        Compare();
        Both(0, new SpadesAction.Start());
        var dice = new Random(seed);
        // Random bids can lose points for ever, so those games stop after a few hands.
        for (var guard = 0; guard < 5000 && old.Phase != SpadesPhase.GameOver && !(anyLegal && old.DealNumber > 8); guard++)
        {
            Compare();
            if (SpadesGame.SeatToAct(old) is not int seat)
            {
                Both(0, new SpadesAction.NextHand());
                continue;
            }
            var choice = SpadesAI.Decide(old, seat, rng)!;
            Assert.Equal(choice, shared.Decide(now, seat, rng));
            // Moves that must be refused, in the same words.
            if (dice.Next(4) == 0)
            {
                Both((seat + 1) % 4, new SpadesAction.Play(old.Players[(seat + 1) % 4].Hand.FirstOrDefault()));
                Both((seat + 1) % 4, new SpadesAction.Bid(3));
                Both(seat, new SpadesAction.Bid(14));
                Both(seat, new SpadesAction.NextHand());
                Both(seat, new SpadesAction.Start());
                var bad = old.Players[seat].Hand.Where(c => SpadesGame.WhyNot(old, seat, c) is not null).ToList();
                if (bad.Count > 0) Both(seat, new SpadesAction.Play(bad[dice.Next(bad.Count)]));
            }
            // Any legal move reaches bids and hands the computer never would.
            if (anyLegal && old.Phase == SpadesPhase.Play)
            {
                var legal = SpadesGame.LegalPlays(old, seat);
                choice = new SpadesAction.Play(legal[dice.Next(legal.Count)]);
            }
            else if (anyLegal)
            {
                choice = new SpadesAction.Bid(dice.Next(5));
            }
            Both(seat, choice);
        }
        Compare();
        if (!anyLegal) Assert.Equal(SpadesPhase.GameOver, now.Phase);

        seen.MadeNil |= old.Log.Events.Any(e => e.Text.EndsWith("nil came in.", StringComparison.Ordinal));
        seen.FailedNil |= old.Log.Events.Any(e => e.Text.Contains("nil went down", StringComparison.Ordinal));
        seen.Bags |= old.Log.Events.Any(e => e.Text.Contains("bag bin", StringComparison.Ordinal));
    }

    private static string Drawn(SpadesState s) => JsonSerializer.Serialize(new
    {
        s.Phase, s.Dealer, s.DealNumber, s.Turn, s.Leader, s.Trick, s.TricksPlayed, s.SpadesBroken, s.LastTrick,
        s.PlayedThisHand, s.Scores, s.Bags, s.History, s.Winner,
        Players = s.Players.Select(p => new { p.Index, p.Name, p.Occupant, p.Bid, p.Tricks, p.Team }),
    });

    [Fact]
    public void The_warm_up_runs() => SharedSpadesEngine.WarmUp();

    [Fact]
    public void A_fault_while_choosing_a_bid_stops_the_table()
    {
        var settings = Table.Settings(GameKind.Spades);
        var speaker = new RecordingSpeaker();
        var engine = new SharedSpadesEngine(0);
        var s = new SpadesSession(settings, new Announcer(settings.Announcements, speaker), engine, new RandomSource(5));
        s.Start();
        Assert.True(s.IsMyTurn);
        engine.Table.Engine.Execute("SH.Host.legal = function () { throw new Error('broken on purpose'); };");
        // The bid changes nothing until it is placed, so the answer kept from before is dropped here.
        engine.Forget();
        _ = s.Secondary;
        Assert.True(s.IsBroken);
        Assert.Single(speaker.Spoken, x => x.Text.Contains("fault", StringComparison.Ordinal));
        s.Advance();
        Assert.False(s.IsBroken);
    }

    /// <summary>A table whose first look fails, when there was one before it.</summary>
    [Fact]
    public void A_table_that_fails_to_open_leaves_the_last_one_to_draw()
    {
        var engine = new FailsSecondTime();
        var first = engine.Make();
        Assert.ThrowsAny<Exception>(engine.Make);
        Assert.Null(engine.SeatToAct(first));
        Assert.Equal("", engine.Say("status"));
    }

    private sealed class FailsSecondTime() : SharedEngine<SpadesState, SpadesAction>("spades", 0, null)
    {
        private int _made;
        public SpadesState Make()
        {
            _made++;
            return Open(SpadesGame.CreateGame(new SpadesConfig()), new { Names = new[] { "A", "B", "C", "D" } });
        }
        protected override void Fill(SpadesState state, int seat)
        {
            if (_made > 1) throw new InvalidOperationException("broken on purpose");
        }
        protected override WireAction Write(SpadesAction action) => new("unknown");
        protected override SpadesAction? Read(WireAction action) => null;
        public override int Seats(SpadesState state) => 4;
        public override Occupant OccupantOf(SpadesState state, int seat) => Occupant.Bot;
        public override EventLog Log(SpadesState state) => state.Log;
        public override bool PausesBefore(SpadesState state, SpadesAction action) => false;
    }

    [Fact]
    public void A_fault_stops_the_table_and_a_new_game_recovers()
    {
        var settings = Table.Settings(GameKind.Spades);
        var speaker = new RecordingSpeaker();
        var engine = new SharedSpadesEngine(0);
        var s = new SpadesSession(settings, new Announcer(settings.Announcements, speaker), engine, new RandomSource(5));
        s.Start();
        engine.Table.Engine.Execute("SH.View.forSeat = function () { throw new Error('broken on purpose'); };");
        Table.Control(s, "nil").Action();

        Assert.True(s.IsBroken);
        Assert.Equal(GameSession.BrokenText, s.Status);
        Assert.Single(speaker.Spoken, x => x.Text.Contains("fault", StringComparison.Ordinal));
        // Everything the screen draws and every key still answers.
        _ = (s.Hand, s.Seats, s.TableLines, s.TableNote, s.Scores, s.History, s.Secondary);
        Assert.All(s.Reviews, r => Assert.Equal(GameSession.BrokenText, r.Text()));
        s.Activate(s.Hand[0]);

        s.Advance();
        Assert.False(s.IsBroken);
        Assert.Equal(SpadesPhase.Bidding, s.State.Phase);
    }
}
