using System.Text.Json;
using TheCardPlace.Hearts;
using TheCardPlace.Play.Shared;

namespace TheCardPlace.Play.Tests;

/// <summary>
/// The shared rules against the C# ones they replace: the same cards, the same moves, and every
/// spoken line, review sentence, refusal and computer choice compared. Goes when the C# rules go.
/// </summary>
public class SharedHeartsTests
{
    /// <summary>
    /// Gives the shared rules' shuffle the numbers that make it deal what the C# shuffle would.
    /// The two start from packs in a different order, so the same numbers would not.
    /// </summary>
    private sealed class SameDeal(ulong seed)
    {
        private readonly RandomSource _rng = new(seed);
        private readonly Queue<double> _numbers = new();

        public double Next()
        {
            if (_numbers.Count == 0)
            {
                var want = Card.FullDeck.Shuffled(_rng);
                var pack = (from s in "CDSH" from r in "AKQJT98765432" select $"{r}{s}").ToList();
                for (var i = pack.Count - 1; i > 0; i--)
                {
                    var j = pack.IndexOf(want[i].Id);
                    (pack[i], pack[j]) = (pack[j], pack[i]);
                    _numbers.Enqueue((j + 0.5) / (i + 1));
                }
            }
            return _numbers.Dequeue();
        }
    }

    /// <summary>
    /// Every target from every seat, half with the computer's choices and half with any legal
    /// pass and card. A target of 1 ends at the first hand, where ties are common.
    /// </summary>
    [Fact]
    public void Whole_games_match_the_old_engine_word_for_word()
    {
        int ties = 0, moons = 0, seed = 0;
        foreach (var anyLegal in new[] { false, true })
            foreach (var target in new[] { 1, 1, 1, 50, 100 })
                for (var viewer = 0; viewer < 4; viewer++)
                {
                    var end = PlayBoth(++seed, viewer, target, anyLegal);
                    if (end.Winner is null) ties++;
                    moons += end.History.Count(h => h.Shooter is not null);
                }
        Assert.True(ties > 0, "no game was tied, so the tie sentences were not compared");
        Assert.True(moons > 0, "nobody shot the moon, so its sentence was not compared");
    }

    private static HeartsState PlayBoth(int seed, int viewer, int target, bool anyLegal)
    {
        HeartsConfig Config() => new() { Names = ["Ann", "Bo", "Cy", "Di"], PointsToWin = target };
        var old = HeartsGame.CreateGame(Config());
        var oldRng = new RandomSource((ulong)seed);
        var shared = new SharedHeartsEngine(viewer, new SameDeal((ulong)seed).Next);
        var now = shared.CreateTable(Config());
        var rng = new RandomSource(1);
        var heard = 0;

        void Both(int seat, HeartsAction action)
        {
            var a = HeartsGame.ApplyAction(old, seat, action, oldRng);
            var b = shared.Apply(now, seat, action, rng);
            Assert.Equal(a, b);
        }

        void Compare()
        {
            var oldEvents = old.Log.EventsFor(viewer, 0);
            for (; heard < oldEvents.Count; heard++)
            {
                Assert.Equal(oldEvents[heard].Text, now.Log.Events[heard].Text);
                Assert.Equal(oldEvents[heard].Audience, now.Log.Events[heard].Audience);
                Assert.Equal(AnnouncementCategories.ForEvent(oldEvents[heard], viewer), AnnouncementCategories.ForEvent(now.Log.Events[heard], viewer));
            }
            Assert.Equal(heard, now.Log.Events.Count);

            Assert.Equal(HeartsReview.Status(old, viewer), shared.Say("status"));
            Assert.Equal(HeartsReview.Hand(old, viewer), shared.Say("hand"));
            Assert.Equal(HeartsReview.Trick(old, viewer), shared.Say("trick"));
            Assert.Equal(HeartsReview.LastTrick(old, viewer), shared.Say("lastTrick"));
            Assert.Equal(HeartsReview.Scores(old, viewer), shared.Say("scores"));
            Assert.Equal(HeartsReview.PointsSoFar(old, viewer), shared.Say("pointsSoFar"));
            if (old.Trick.Any(t => t.Card == HeartsCards.QueenOfSpades))
                Assert.EndsWith("The queen of spades is in this trick.", shared.Say("pointsSoFar"));
            Assert.Equal(HeartsReview.CardsPlayed(old, viewer), shared.Say("cardsPlayed"));
            Assert.Equal(HeartsReview.PlayOrder(old, viewer), shared.Say("playOrder"));
            Assert.Equal(HeartsReview.Who(old, viewer), shared.Say("who"));

            Assert.Equal(HeartsGame.SeatToAct(old), shared.SeatToAct(now));
            Assert.Equal(HeartsGame.CanDeal(old), shared.CanDeal);
            if (HeartsGame.SeatToAct(old) == viewer && old.Phase == HeartsPhase.Play)
                foreach (var c in old.Players[viewer].Hand) Assert.Equal(HeartsGame.WhyNot(old, viewer, c), shared.WhyNot(c));

            // What the screen draws, apart from what this seat may not see.
            Assert.Equal(Drawn(old), Drawn(now));
            for (var seat = 0; seat < 4; seat++)
                Assert.Equal(seat == viewer ? old.Players[seat].Hand : Enumerable.Repeat(default(Card), old.Players[seat].Hand.Count), now.Players[seat].Hand);
        }

        Compare();
        Both(0, new HeartsAction.Start());
        var dice = new Random(seed);
        for (var guard = 0; guard < 5000 && old.Phase != HeartsPhase.GameOver; guard++)
        {
            Compare();
            if (HeartsGame.SeatToAct(old) is not int seat)
            {
                Both(0, new HeartsAction.NextHand());
                continue;
            }
            var choice = HeartsAI.Decide(old, seat, rng)!;
            Assert.Equal(Snapshot.Json(choice), Snapshot.Json(shared.Decide(now, seat, rng)!));
            // Moves that must be refused, in the same words. (One is left out because the reasons
            // differ: a pass with both a repeated card and one not held. The screen can't send it.)
            if (dice.Next(4) == 0)
            {
                Both((seat + 1) % 4, new HeartsAction.Play(old.Players[seat].Hand[0]));
                Both(seat, new HeartsAction.Pass(old.Players[seat].Hand.Take(2).ToList()));
                Both(seat, new HeartsAction.NextHand());
                Both(seat, new HeartsAction.Pass([old.Players[seat].Hand[0], old.Players[seat].Hand[0], old.Players[seat].Hand[^1]]));
                var bad = old.Players[seat].Hand.Where(c => HeartsGame.WhyNot(old, seat, c) is not null).ToList();
                if (bad.Count > 0) Both(seat, new HeartsAction.Play(bad[dice.Next(bad.Count)]));
            }
            // Any legal move reaches hands the computer never would, and cards passed in any order.
            if (anyLegal && old.Phase == HeartsPhase.Play)
            {
                var legal = HeartsGame.LegalPlays(old, seat);
                choice = new HeartsAction.Play(legal[dice.Next(legal.Count)]);
            }
            else if (anyLegal)
            {
                var cards = old.Players[seat].Hand.ToArray();
                dice.Shuffle(cards);
                choice = new HeartsAction.Pass(cards.Take(3).ToList());
            }
            Both(seat, choice);
        }
        Compare();
        Assert.Equal(HeartsPhase.GameOver, now.Phase);
        return now;
    }

    private static string Drawn(HeartsState s) => JsonSerializer.Serialize(new
    {
        s.Phase, s.DealNumber, s.PassDirection, s.Turn, s.Leader, s.Trick, s.TricksPlayed, s.HeartsBroken, s.LastTrick, s.History, s.Winner,
        s.PassedIn,
        Players = s.Players.Select(p => new { p.Index, p.Name, p.Occupant, p.Score, p.HandPoints, Taken = p.Taken.Select(c => c.Id), p.TakenPoints, p.HasQueen }),
    });

    [Fact]
    public void A_state_from_the_last_game_is_refused()
    {
        var engine = new SharedHeartsEngine(0);
        var first = engine.CreateTable(new HeartsConfig());
        engine.CreateTable(new HeartsConfig());
        Assert.Throws<InvalidOperationException>(() => engine.Apply(first, 0, new HeartsAction.Start(), new RandomSource()));
    }

    [Fact]
    public void The_config_says_who_sits_where()
    {
        var state = new SharedHeartsEngine(0).CreateTable(new HeartsConfig { Occupants = [Occupant.Bot, Occupant.Human] });
        Assert.Equal([Occupant.Bot, Occupant.Human, Occupant.Bot, Occupant.Bot], state.Players.Select(p => p.Occupant));
    }

    [Fact]
    public void The_warm_up_runs() => SharedHeartsEngine.WarmUp();

    /// <summary>Scoring a trick fails inside the rules, or the answer after a move can't be read.</summary>
    [Theory]
    [InlineData("SH.Cards.beats = function () { throw new Error('broken on purpose'); };")]
    [InlineData("SH.View.forSeat = function () { throw new Error('broken on purpose'); };")]
    public void A_fault_stops_the_table_and_a_new_game_recovers(string sabotage)
    {
        var settings = Table.Settings(GameKind.Hearts);
        var speaker = new RecordingSpeaker();
        var engine = new SharedHeartsEngine(0);
        var s = new HeartsSession(settings, new Announcer(settings.Announcements, speaker), engine, new RandomSource(5));
        s.Start();
        engine.Table.Engine.Execute(sabotage);
        foreach (var c in s.Hand.Take(3).ToList()) s.Activate(c);
        s.Primary.Action();
        for (var i = 0; i < 4 && !s.IsBroken; i++) s.Activate(s.Hand.First(h => h.Playable));

        Assert.True(s.IsBroken);
        Assert.Equal(GameSession.BrokenText, s.Status);
        Assert.Equal(SpokenText.Plain(GameSession.BrokenText), speaker.Spoken[^1].Text);
        Assert.Single(speaker.Spoken, x => x.Text.Contains("fault", StringComparison.Ordinal));
        Assert.Contains(s.Log, l => l.StartsWith("Fault", StringComparison.Ordinal));
        Assert.Equal("Start a new game", s.Primary.Title);
        Assert.True(s.Primary.Enabled);
        Assert.False(s.InProgress);
        // Everything the screen draws and every key still answers.
        _ = (s.Hand, s.Seats, s.TableLines, s.TableNote, s.Scores, s.History, s.Secondary);
        Assert.All(s.Reviews, r => Assert.Equal(GameSession.BrokenText, r.Text()));
        s.Activate(s.Hand[0]);
        Assert.False(s.ReceiveRemote(1, new HeartsAction.NextHand()).IsOk);

        s.Advance();
        Assert.False(s.IsBroken);
        Assert.Equal(HeartsPhase.Passing, s.State.Phase);
        Assert.Equal("Choose three cards to pass to the left.", s.Status);
    }

    [Fact]
    public void Two_unseeded_games_get_different_cards()
    {
        string Deal()
        {
            var engine = new SharedHeartsEngine(0);
            var state = engine.CreateTable(new HeartsConfig());
            engine.Apply(state, 0, new HeartsAction.Start(), new RandomSource());
            return string.Join(" ", state.Players[0].Hand.Select(c => c.Id));
        }
        Assert.NotEqual(Deal(), Deal());
    }
}
