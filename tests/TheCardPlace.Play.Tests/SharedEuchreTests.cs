using System.Text.Json;
using TheCardPlace.Euchre;
using TheCardPlace.Play.Shared;

namespace TheCardPlace.Play.Tests;

/// <summary>
/// The shared rules against the C# ones they replace: the same cards, the same moves, and every
/// spoken line, review sentence, refusal and computer choice compared. Goes when the C# rules go.
/// </summary>
public class SharedEuchreTests
{
    private sealed class Seen
    {
        public bool Alone, SatOut, ThrownIn, TurnedDown, Euchred, Stuck;
    }

    /// <summary>
    /// Every seat, half with the computer's choices and half with any legal bid and card. Hard is
    /// the skill whose only chance is in its bids, and both sides are given the same numbers there.
    /// </summary>
    [Fact]
    public void Whole_games_match_the_old_engine_word_for_word()
    {
        var seen = new Seen();
        var seed = 0;
        foreach (var anyLegal in new[] { false, true })
            foreach (var (target, stick, alone) in new[] { (5, false, true), (10, true, true), (10, false, false), (15, true, true) })
                for (var viewer = 0; viewer < 4; viewer++)
                    PlayBoth(++seed, viewer, target, stick, alone, anyLegal, seen);
        Assert.True(seen.Alone, "nobody went alone, so those sentences were not compared");
        Assert.True(seen.SatOut, "the viewer never sat out, so those sentences were not compared");
        Assert.True(seen.ThrownIn, "no hand was thrown in, so its sentences were not compared");
        Assert.True(seen.TurnedDown, "no upcard was turned down, so those sentences were not compared");
        Assert.True(seen.Euchred, "nobody was euchred, so those sentences were not compared");
        Assert.True(seen.Stuck, "the dealer was never stuck, so that refusal was not compared");
    }

    private static void PlayBoth(int seed, int viewer, int target, bool stick, bool alone, bool anyLegal, Seen seen)
    {
        EuchreConfig Config() => new()
        {
            Names = ["Ann", "Bo", "Cy", "Di"], PointsToWin = target, StickTheDealer = stick, AllowAlone = alone, Difficulty = Difficulty.Hard,
        };
        var match = seed % 2 == 0 ? new EuchreMatch([2, 1], 4, 1) : null;
        var old = EuchreGame.CreateGame(Config());
        if (match is not null)
        {
            old.GamesWon = [.. match.GamesWon];
            old.GameNumber = match.GameNumber;
            old.Dealer = match.Dealer;
        }
        var oldRng = new RandomSource((ulong)seed);
        var deal = new EuchreDealer(new RandomSource((ulong)seed), drawsDealer: match is null);
        var shared = new SharedEuchreEngine(viewer, deal.Next);
        var now = shared.CreateTable(Config(), match);
        var rng = new RandomSource(1);
        var heard = 0;

        void Both(int seat, EuchreAction action)
        {
            var a = EuchreGame.ApplyAction(old, seat, action, oldRng);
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

            Assert.Equal(EuchreReview.Status(old, viewer), shared.Say("status"));
            Assert.Equal(EuchreReview.TurnPrompt(old, viewer), shared.Say("prompt"));
            Assert.Equal(EuchreReview.PlayHint(old, viewer), shared.Say("hint"));
            Assert.Equal(EuchreReview.Hand(old, viewer), shared.Say("hand"));
            Assert.Equal(EuchreReview.Trick(old, viewer), shared.Say("trick"));
            Assert.Equal(EuchreReview.LastTrick(old, viewer), shared.Say("lastTrick"));
            Assert.Equal(EuchreReview.Scores(old, viewer), shared.Say("scores"));
            Assert.Equal(EuchreReview.TrumpAndPartner(old, viewer), shared.Say("trump"));
            Assert.Equal(EuchreReview.CardsPlayed(old, viewer), shared.Say("cardsPlayed"));
            Assert.Equal(EuchreReview.PlayOrder(old, viewer), shared.Say("playOrder"));
            Assert.Equal(EuchreReview.HandResult(old, viewer), shared.Say("result"));
            Assert.Equal(EuchreReview.DealReveal(old) ?? "", shared.Say("reveal"));
            // From any other seat there is a person at the table, so it isn't only the computer.
            var who = EuchreReview.WhoIsHere(old, viewer);
            Assert.Equal(viewer == 0 ? who : who.Replace("You are playing against the computer. ", "", StringComparison.Ordinal), shared.Say("who"));

            Assert.Equal(EuchreGame.SeatToAct(old), shared.SeatToAct(now));
            if (old.Phase == EuchrePhase.Play && old.Turn == viewer)
                foreach (var c in old.Players[viewer].Hand) Assert.Equal(EuchreGame.WhyNot(old, viewer, c), shared.WhyNot(c));

            // What the screen draws, apart from what this seat may not see.
            Assert.Equal(Drawn(old), Drawn(now));
            var over = old.Phase is EuchrePhase.HandOver or EuchrePhase.GameOver;
            Assert.Equal(over || old.Dealer == viewer ? old.Discard : null, now.Discard);
            Assert.Equal(over ? old.Kitty : [], now.Kitty);
            for (var seat = 0; seat < 4; seat++)
                Assert.Equal(seat == viewer ? old.Players[seat].Hand : Enumerable.Repeat(default(Card), old.Players[seat].Hand.Count), now.Players[seat].Hand);
        }

        Compare();
        Both(0, new EuchreAction.Start());
        var dice = new Random(seed);
        // Random play can go on for ever without stick the dealer, so those games stop after a few hands.
        for (var guard = 0; guard < 5000 && old.Phase != EuchrePhase.GameOver && !(anyLegal && old.HandNumber > 12); guard++)
        {
            Compare();
            seen.Alone |= old.Alone;
            seen.SatOut |= old.SittingOut == viewer && old.Phase == EuchrePhase.Play;
            seen.ThrownIn |= old.Result?.ThrownIn == true;
            seen.TurnedDown |= old.Phase == EuchrePhase.Play && old.UpcardStatus == EuchreUpcardStatus.TurnedDown;
            seen.Euchred |= old.Result?.Euchred == true;
            if (EuchreGame.SeatToAct(old) is not int seat)
            {
                Both(0, new EuchreAction.NextHand());
                continue;
            }
            var choice = EuchreAI.Decide(old, seat, new RandomSource((ulong)guard))!;
            deal.Bidding = new RandomSource((ulong)guard);
            Assert.Equal(choice, shared.Decide(now, seat, rng));
            deal.Bidding = null;

            // Moves that must be refused, in the same words.
            if (dice.Next(4) == 0)
            {
                var other = (seat + 1) % 4;
                var mine = old.Players[seat].Hand;
                Both(other, new EuchreAction.OrderUp(false));
                Both(other, new EuchreAction.Pass());
                Both(other, new EuchreAction.CallSuit(Suit.Clubs, false));
                Both(other, new EuchreAction.Discard(mine[0]));
                Both(other, new EuchreAction.Play(mine[0]));
                Both(seat, new EuchreAction.NextHand());
                Both(seat, new EuchreAction.Start());
                if (old.DeniedSuit is { } denied) Both(seat, new EuchreAction.CallSuit(denied, false));
                if (old.Phase == EuchrePhase.Discard) Both(seat, new EuchreAction.Discard(old.Players[other].Hand[0]));
                var bad = old.Phase == EuchrePhase.Play ? mine.Where(c => EuchreGame.WhyNot(old, seat, c) is not null).ToList() : [];
                if (bad.Count > 0) Both(seat, new EuchreAction.Play(bad[dice.Next(bad.Count)]));
            }
            if (stick && old.Phase == EuchrePhase.Bid2 && old.Dealer == seat)
            {
                seen.Stuck = true;
                Both(seat, new EuchreAction.Pass());
            }
            if (anyLegal) choice = Any(old, seat, dice);
            Both(seat, choice);
        }
        Compare();
        if (!anyLegal) Assert.Equal(EuchrePhase.GameOver, now.Phase);
    }

    /// <summary>Any legal move, which reaches bids and hands the computer never would.</summary>
    private static EuchreAction Any(EuchreState s, int seat, Random dice)
    {
        var hand = s.Players[seat].Hand;
        switch (s.Phase)
        {
            case EuchrePhase.Bid1:
                return dice.Next(6) == 0 ? new EuchreAction.OrderUp(dice.Next(2) == 0) : new EuchreAction.Pass();
            case EuchrePhase.Bid2:
                if (dice.Next(4) > 0 && !(s.Config.StickTheDealer && s.Dealer == seat)) return new EuchreAction.Pass();
                var suits = EuchreCards.Suits.Where(x => x != s.DeniedSuit).ToList();
                return new EuchreAction.CallSuit(suits[dice.Next(suits.Count)], dice.Next(2) == 0);
            case EuchrePhase.Discard:
                return new EuchreAction.Discard(hand[dice.Next(hand.Count)]);
            default:
                var legal = EuchreGame.LegalPlays(s, seat);
                return new EuchreAction.Play(legal[dice.Next(legal.Count)]);
        }
    }

    private static string Drawn(EuchreState s) => JsonSerializer.Serialize(new
    {
        s.Phase, s.Dealer, s.HandNumber, s.Turn, s.Leader, s.Scores, s.GamesWon, s.GameNumber, s.GameWinner,
        s.Trump, s.Maker, s.Alone, s.SittingOut, s.Upcard, s.UpcardStatus, s.DeniedSuit, s.Trick, s.LastTrick, s.Played, s.TrickLog,
        Players = s.Players.Select(p => new { p.Index, p.Name, p.Occupant, p.TricksWon }),
        Result = s.Result is { } r ? new { r.ThrownIn, r.Made, r.Euchred, r.Alone, r.Trump, r.Maker, r.Deltas, r.Label } : null,
        History = s.History.Select(h => new { h.HandNumber, h.GameNumber, h.Dealer, h.Trump, h.Maker, h.Alone, h.Result.ThrownIn, h.Result.Label }),
    });

    /// <summary>
    /// Random numbers for the shared rules: the first dealer, when one is drawn, then a shuffle for
    /// each hand.
    /// </summary>
    private sealed class EuchreDealer(RandomSource rng, bool drawsDealer)
    {
        private bool _drawsDealer = drawsDealer;
        private SameDeal? _deal;

        /// <summary>Where the numbers come from while the computer is choosing.</summary>
        public RandomSource? Bidding { get; set; }

        public double Next()
        {
            if (Bidding is not null) return Bidding.NextUnit();
            if (_drawsDealer)
            {
                _drawsDealer = false;
                return (rng.NextInt(EuchreGame.Seats) + 0.5) / EuchreGame.Seats;
            }
            _deal ??= new SameDeal(rng, EuchreCards.Deck, "CSHD", ranks: "AKQJT9");
            return _deal.Next();
        }
    }

    [Fact]
    public void The_warm_up_runs() => SharedEuchreEngine.WarmUp();

    /// <summary>A table that has just stopped for the player's bid, or after a whole hand.</summary>
    private static (EuchreSession Session, SharedEuchreEngine Engine, RecordingSpeaker Speaker) Stopped(EuchrePhase? at = null)
    {
        var settings = Table.Settings(GameKind.Euchre);
        var speaker = new RecordingSpeaker();
        var engine = new SharedEuchreEngine(0);
        var s = new EuchreSession(settings, new Announcer(settings.Announcements, speaker), engine, new RandomSource(5));
        s.Start();
        for (var guard = 0; guard < 200 && at is not null && s.State.Phase != at; guard++)
        {
            Assert.True(s.IsMyTurn, s.Status);
            switch (engine.Decide(s.State, 0, new RandomSource(1)))
            {
                case EuchreAction.Play p: s.Activate(Table.CardIn(s, p.Card)); break;
                case EuchreAction.Discard d: s.Activate(Table.CardIn(s, d.Card)); break;
                default: s.Secondary[^1].Action(); break;
            }
        }
        if (at is not null) Assert.Equal(at, s.State.Phase);
        speaker.Spoken.Clear();
        return (s, engine, speaker);
    }

    private static void AssertBrokenOnce(EuchreSession s, RecordingSpeaker speaker)
    {
        Assert.True(s.IsBroken);
        Assert.Single(speaker.Spoken, x => x.Text.Contains("fault", StringComparison.Ordinal));
        Assert.Equal(GameSession.BrokenText, s.Status);
        _ = (s.Hand, s.Seats, s.TableLines, s.TableNote, s.Scores, s.History, s.Secondary);
        s.Advance();
        Assert.False(s.IsBroken);
    }

    /// <summary>A question that fails is a fault too, whether the screen, a key or the turn asks it.</summary>
    [Theory]
    [InlineData("SH.Words.status")]
    [InlineData("SH.Words.hand")]
    [InlineData("SH.Host.legal")]
    public void A_fault_in_a_question_stops_the_table(string broken)
    {
        var (s, engine, speaker) = Stopped(EuchrePhase.Play);
        engine.Table.Engine.Execute(broken + " = function () { throw new Error('broken on purpose'); };");
        if (broken == "SH.Words.hand") s.Announcer.Request(s.Reviews.First(r => r.Key == 'h').Text());
        else if (broken == "SH.Words.status") _ = s.Status;
        else
        {
            s.Activate(s.Hand.First(c => c.Playable));
            _ = s.Hand;
        }
        AssertBrokenOnce(s, speaker);
    }

    [Theory]
    [InlineData("SH.Host.canDeal")]
    [InlineData("SH.Host.configure")]
    [InlineData("SH.Words.prompt")]
    [InlineData("SH.Words.status")]
    public void A_fault_as_the_next_hand_is_dealt_stops_the_table(string broken)
    {
        var (s, engine, speaker) = Stopped(EuchrePhase.HandOver);
        engine.Table.Engine.Execute(broken + " = function () { throw new Error('broken on purpose'); };");
        s.Advance();
        // The computer players may have had the whole bidding, so the turn can come round in the play.
        for (var guard = 0; guard < 20 && !s.IsBroken && s.IsMyTurn; guard++) _ = s.Status;
        AssertBrokenOnce(s, speaker);
    }

    [Fact]
    public void The_computers_skill_can_change_between_hands()
    {
        var (s, engine, _) = Stopped(EuchrePhase.HandOver);
        s.Settings.For(GameKind.Euchre).Difficulty = Difficulty.Easy;
        s.Advance();
        Assert.Contains("\"difficulty\":\"easy\"", engine.Table.Save(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_fault_stops_the_table_and_a_new_game_recovers()
    {
        var settings = Table.Settings(GameKind.Euchre);
        var speaker = new RecordingSpeaker();
        var engine = new SharedEuchreEngine(0);
        var s = new EuchreSession(settings, new Announcer(settings.Announcements, speaker), engine, new RandomSource(5));
        s.Start();
        engine.Table.Engine.Execute("SH.View.forSeat = function () { throw new Error('broken on purpose'); };");
        if (s.Secondary.Count > 0) s.Secondary[^1].Action();
        else s.Activate(s.Hand.First(c => c.Playable));

        Assert.True(s.IsBroken);
        Assert.Equal(GameSession.BrokenText, s.Status);
        Assert.Single(speaker.Spoken, x => x.Text.Contains("fault", StringComparison.Ordinal));
        // Everything the screen draws and every key still answers.
        _ = (s.Hand, s.Seats, s.TableLines, s.TableNote, s.Scores, s.History, s.Secondary);
        Assert.All(s.Reviews, r => Assert.Equal(GameSession.BrokenText, r.Text()));
        s.Activate(s.Hand[0]);

        s.Advance();
        Assert.False(s.IsBroken);
        Assert.NotEqual(EuchrePhase.Idle, s.State.Phase);
    }
}
