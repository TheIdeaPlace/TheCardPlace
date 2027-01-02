using System.Text.Json;
using TheCardPlace.Play.Shared;
using TheCardPlace.Sheephead;

namespace TheCardPlace.Play.Tests;

/// <summary>
/// The shared rules against the C# ones they replace: the same cards, the same moves, and every
/// spoken line, review sentence, refusal and computer choice compared. Goes when the C# rules go.
/// </summary>
public class SharedSheepheadTests
{
    private sealed class Seen
    {
        public bool Leaster, Redeal, Alone, Partner, Secret, PickerHoldsJack, JackBuried, BlackQueens, RedQueens, TwoDoublers;
        public HashSet<string> Labels { get; } = [];
    }

    /// <summary>
    /// Every table size, skill and way of settling a hand nobody picks; half with the computer's
    /// choices, and half with any legal move, which passes, picks and buries as no computer would.
    /// </summary>
    [Fact]
    public void Whole_hands_match_the_old_engine_word_for_word()
    {
        var seen = new Seen();
        var seed = 0;
        foreach (var players in new[] { 3, 4, 5, 6 })
            foreach (var allPass in Enum.GetValues<SheepheadAllPass>())
                foreach (var skill in Enum.GetValues<Difficulty>())
                    foreach (var anyLegal in new[] { false, true })
                        PlayBoth(++seed, players, allPass, skill, anyLegal, seen);
        Assert.True(seen.Leaster, "no leaster was played, so its sentences were not compared");
        Assert.True(seen.Redeal, "no hand was thrown in, so its sentences were not compared");
        Assert.True(seen.Alone, "no picker played alone, so those sentences were not compared");
        Assert.True(seen.Partner, "no partner was shown, so those sentences were not compared");
        Assert.True(seen.Secret, "the viewer was never the secret partner, so those sentences were not compared");
        Assert.True(seen.PickerHoldsJack, "the viewer never picked with the jack of diamonds, so those sentences were not compared");
        Assert.True(seen.JackBuried, "the jack of diamonds was never buried, so that summary was not compared");
        Assert.True(seen.BlackQueens && seen.RedQueens && seen.TwoDoublers, "not every doubler came up");
        Assert.Equal(7, seen.Labels.Count);
    }

    private static void PlayBoth(int seed, int players, SheepheadAllPass allPass, Difficulty skill, bool anyLegal, Seen seen)
    {
        var viewer = seed % players;
        SheepheadConfig Config() => new()
        {
            // "You" takes different verbs from a name.
            Names = new[] { seed % 3 == 0 ? "You" : "Ann", "Bo", "Cy", "Di", "Ed", "Fay" }[..players].ToList(), Players = players, Difficulty = skill,
            AllPass = allPass, BlackQueenDoubler = true, RedQueenDoubler = true, RedealDoubler = true,
        };
        var old = SheepheadGame.CreateGame(Config());
        var oldRng = new RandomSource((ulong)seed);
        var deal = new SheepheadDealer(new RandomSource((ulong)seed), players);
        var shared = new SharedSheepheadEngine(viewer, deal.Next);
        var now = shared.CreateTable(Config());
        var rng = new RandomSource(1);
        var heard = 0;

        void Both(int seat, SheepheadAction action)
        {
            var a = SheepheadGame.ApplyAction(old, seat, action, oldRng);
            var b = shared.Apply(now, seat, action, rng);
            Assert.Equal((a.IsOk, a.IsFault, a.Reason), (b.IsOk, b.IsFault, b.Reason is { } why ? Prose.AsSentence(why) : null));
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

            Assert.Equal(SheepheadReview.Status(old, viewer), shared.Say("status"));
            Assert.Equal(SheepheadReview.Prompt(old, viewer), shared.Say("prompt"));
            Assert.Equal(SheepheadReview.Hand(old, viewer), shared.Say("hand"));
            Assert.Equal(SheepheadReview.Trick(old, viewer), shared.Say("trick"));
            Assert.Equal(SheepheadReview.LastTrick(old, viewer), shared.Say("lastTrick"));
            Assert.Equal(SheepheadReview.Scores(old, viewer), shared.Say("scores"));
            Assert.Equal(SheepheadReview.Picker(old, viewer), shared.Say("picker"));
            Assert.Equal(SheepheadReview.CardsPlayed(old, viewer), shared.Say("cardsPlayed"));
            Assert.Equal(SheepheadReview.PlayOrder(old, viewer), shared.Say("playOrder"));
            Assert.Equal(SheepheadReview.ResultHeadline(old, viewer), shared.Say("result"));
            Assert.Equal(SheepheadReview.BlindReveal(old), shared.Say("reveal"));

            Assert.Equal(SheepheadGame.SeatToAct(old), shared.SeatToAct(now));
            Assert.Equal(SheepheadGame.CanDeal(old), shared.CanDeal);
            if (old.Phase == SheepheadPhase.Play && old.Turn == viewer)
                foreach (var c in old.Players[viewer].Hand)
                    Assert.Equal(SheepheadGame.WhyNot(old, viewer, c), shared.WhyNot(c) is { } why ? Prose.AsSentence(why) : null);

            // What the screen draws, apart from what this seat may not see.
            Assert.Equal(Drawn(old), Drawn(now));
            for (var seat = 0; seat < players; seat++)
            {
                Assert.Equal(seat == viewer ? old.Players[seat].Hand : Blank(old.Players[seat].Hand.Count), now.Players[seat].Hand);
                Assert.Equal(SheepheadReview.RoleTags(old, seat, viewer), SheepheadReview.RoleTags(now, seat, viewer));
            }
            foreach (var c in old.Players[viewer].Hand)
                Assert.Equal(SheepheadReview.Describe(c, old, viewer), SheepheadReview.Describe(c, now, viewer));

            var over = old.Phase == SheepheadPhase.HandOver;
            var mine = over || old.Picker == viewer;
            Assert.Equal(mine ? old.Buried : [], now.Buried);
            Assert.Equal(mine ? old.PickedUp : [], now.PickedUp);
            Assert.Equal(Blank(old.Blind.Count), now.Blind);
            Assert.Equal(mine || old.PartnerRevealed ? old.Alone : false, now.Alone);
            Assert.Equal(over || old.PartnerRevealed || old.Partner == viewer ? old.Partner : null, now.Partner);
            Assert.Equal(old.Doublers.Where(d => over || d.Player == viewer), now.Doublers);
            Assert.Equal(over ? JsonSerializer.Serialize(old.Dealt) : "null", JsonSerializer.Serialize(now.Dealt));
        }

        Compare();
        Both(0, new SheepheadAction.Start());
        var dice = new Random(seed);
        for (var guard = 0; guard < 5000 && old.History.Count < 7; guard++)
        {
            Compare();
            Note(old, viewer, seen);
            if (SheepheadGame.SeatToAct(old) is not int seat)
            {
                Both(0, new SheepheadAction.NextHand());
                continue;
            }
            var choice = SheepheadAI.Decide(old, seat, new RandomSource((ulong)guard))!;
            deal.Legal = old.Phase == SheepheadPhase.Play ? SheepheadGame.LegalPlays(old, seat).Count : 1;
            deal.Choosing = new RandomSource((ulong)guard);
            Assert.Equal(Words(choice), Words(shared.Decide(now, seat, rng)!));
            deal.Choosing = null;

            // Moves that must be refused, in the same words.
            if (dice.Next(4) == 0)
            {
                var other = (seat + 1) % players;
                var hand = old.Players[seat].Hand;
                var theirs = old.Players[other].Hand;
                Both(other, new SheepheadAction.Pick());
                Both(other, new SheepheadAction.Pass());
                if (theirs.Count > 1) Both(other, new SheepheadAction.Bury([theirs[0], theirs[1]]));
                Both(other, new SheepheadAction.Play(hand[0]));
                Both(seat, new SheepheadAction.NextHand());
                Both(seat, new SheepheadAction.Start());
                if (old.Phase == SheepheadPhase.Bury)
                {
                    Both(seat, new SheepheadAction.Bury([hand[0]]));
                    Both(seat, new SheepheadAction.Bury([hand[0], hand[0]]));
                    Both(seat, new SheepheadAction.Bury([hand[0], theirs[0]]));
                }
                if (theirs.Count > 0) Both(seat, new SheepheadAction.Play(theirs[0]));
                var bad = old.Phase == SheepheadPhase.Play ? hand.Where(c => SheepheadGame.WhyNot(old, seat, c) is not null).ToList() : [];
                if (bad.Count > 0) Both(seat, new SheepheadAction.Play(bad[dice.Next(bad.Count)]));
            }
            Both(seat, anyLegal ? Any(old, seat, dice) : choice);
        }
        Compare();
        Note(old, viewer, seen);
        Assert.Equal(7, now.History.Count);
        Assert.All(now.History, h => Assert.Empty(h.Problems));
    }

    private static void Note(SheepheadState s, int viewer, Seen seen)
    {
        var jack = s.Spec.Partner && s.Players[viewer].Hand.Contains(SheepheadGame.PartnerCard);
        seen.Leaster |= s.IsLeaster && s.Result is not null;
        seen.Redeal |= s.RedealDoubler;
        seen.Alone |= s.Spec.Partner && s.PartnerRevealed && s.Alone;
        seen.Partner |= s.PartnerRevealed && s.Partner is not null;
        seen.Secret |= jack && s.Phase == SheepheadPhase.Play && s.Partner == viewer;
        seen.PickerHoldsJack |= jack && s.Phase == SheepheadPhase.Bury && s.Picker == viewer;
        seen.JackBuried |= s.Spec.Partner && s.Buried.Contains(SheepheadGame.PartnerCard) && s.Result is not null;
        seen.BlackQueens |= s.Doublers.Any(d => d.Kind == SheepheadDoublerKind.Black);
        seen.RedQueens |= s.Doublers.Any(d => d.Kind == SheepheadDoublerKind.Red);
        seen.TwoDoublers |= s.Result?.Factor >= 4;
        if (s.Result is { } r) seen.Labels.Add(r.Label);
    }

    /// <summary>Any legal move. One hand in three is passed all the way round.</summary>
    private static SheepheadAction Any(SheepheadState s, int seat, Random dice)
    {
        var hand = s.Players[seat].Hand;
        switch (s.Phase)
        {
            case SheepheadPhase.Pick:
                return s.HandNumber % 3 == 0 || dice.Next(3) > 0 ? new SheepheadAction.Pass() : new SheepheadAction.Pick();
            case SheepheadPhase.Bury:
                // The jack when it is held, half the time, because no computer buries it.
                var first = hand.Contains(SheepheadGame.PartnerCard) && dice.Next(2) == 0 ? SheepheadGame.PartnerCard : hand[dice.Next(hand.Count)];
                var rest = hand.Where(c => c != first).ToList();
                return new SheepheadAction.Bury([first, rest[dice.Next(rest.Count)]]);
            default:
                var legal = SheepheadGame.LegalPlays(s, seat);
                return new SheepheadAction.Play(legal[dice.Next(legal.Count)]);
        }
    }

    private static List<Card> Blank(int count) => Enumerable.Repeat(default(Card), count).ToList();

    /// <summary>An action as text, because one with a list of cards compares by reference.</summary>
    private static string Words(SheepheadAction a) => a switch
    {
        SheepheadAction.Bury b => "bury " + string.Join(" ", b.Cards.Select(c => c.Id)),
        SheepheadAction.Play p => "play " + p.Card.Id,
        _ => a.GetType().Name,
    };

    private static string Drawn(SheepheadState s) => JsonSerializer.Serialize(new
    {
        s.Phase, s.Dealer, s.HandNumber, s.Turn, s.Leader, s.Picker, s.PartnerRevealed, s.IsLeaster, s.PassCount,
        s.Trick, s.LastTrick, s.Played, s.TrickLog, s.PickLog, s.RedealDoubler, s.NextHandDoubler, s.RevealInfo,
        Players = s.Players.Select(p => new { p.Index, p.Name, p.Occupant, p.TricksWon, p.Points, p.Score }),
        Result = s.Result is { } r ? Result(r) : null,
        History = s.History.Select(h => new { h.HandNumber, h.Dealer, h.Names, h.Picker, h.Partner, h.Alone, h.IsLeaster, h.Buried, h.Points, h.ScoresAfter, Result = Result(h.Result) }),
    });

    private static object Result(SheepheadResult r) => new
    {
        r.Leaster, r.PickerPoints, r.OpponentPoints, r.BuriedPoints, r.PickerWins, r.Multiplier, r.Factor, r.Label, r.Deltas,
        Winners = r.Winners.Order(), r.Summary,
    };

    /// <summary>Random numbers for the shared rules: the first dealer, then a shuffle for each deal.</summary>
    private sealed class SheepheadDealer(RandomSource rng, int players)
    {
        private SameDeal? _deal;
        private RandomSource? _choosing;
        private bool _chance;

        /// <summary>Where the numbers come from while the computer is choosing.</summary>
        public RandomSource? Choosing { get => _choosing; set { _choosing = value; _chance = true; } }

        /// <summary>How many cards it is choosing between.</summary>
        public int Legal { get; set; }

        /// The computer's first number is its chance, and its second the card it picks by chance.
        public double Next()
        {
            if (_choosing is not null)
            {
                if (!_chance) return (_choosing.NextInt(Legal) + 0.5) / Legal;
                _chance = false;
                return _choosing.NextUnit();
            }
            if (_deal is not null) return _deal.Next();
            _deal = new SameDeal(rng, SheepheadCards.Deck(players), "CSHD", ranks: "ATKQJ987");
            return (rng.NextInt(players) + 0.5) / players;
        }
    }

    [Fact]
    public void The_warm_up_runs() => SharedSheepheadEngine.WarmUp();

    /// <summary>A table that has stopped for the player at a phase.</summary>
    private static (SheepheadSession Session, SharedSheepheadEngine Engine, RecordingSpeaker Speaker) Stopped(SheepheadPhase at)
    {
        var settings = Table.Settings(GameKind.Sheephead);
        var speaker = new RecordingSpeaker();
        var engine = new SharedSheepheadEngine(0);
        var s = new SheepheadSession(settings, new Announcer(settings.Announcements, speaker), engine, new RandomSource(5));
        s.Start();
        for (var guard = 0; guard < 400 && s.State.Phase != at; guard++)
        {
            switch (engine.Decide(s.State, 0, new RandomSource(1)))
            {
                case SheepheadAction.Bury b:
                    foreach (var c in b.Cards) s.Activate(Table.CardIn(s, c));
                    s.Primary.Action();
                    break;
                case SheepheadAction.Play p: s.Activate(Table.CardIn(s, p.Card)); break;
                case SheepheadAction.Pick or SheepheadAction.Pass:
                    Table.Control(s, at == SheepheadPhase.Bury ? "pick" : "pass").Action();
                    break;
                default: s.Advance(); break;
            }
        }
        Assert.Equal(at, s.State.Phase);
        speaker.Spoken.Clear();
        return (s, engine, speaker);
    }

    private static void Break(SharedSheepheadEngine engine, string function) =>
        engine.Table.Engine.Execute(function + " = function () { throw new Error('broken on purpose'); };");

    private static void AssertBrokenOnce(SheepheadSession s, RecordingSpeaker speaker)
    {
        Assert.True(s.IsBroken);
        Assert.Single(speaker.Spoken, x => x.Text.Contains("fault", StringComparison.Ordinal));
        Assert.Equal(GameSession.BrokenText, s.Status);
        // Everything the screen draws and every key still answers.
        _ = (s.Hand, s.Seats, s.TableLines, s.TableNote, s.Scores, s.History, s.Secondary);
        Assert.All(s.Reviews, r => Assert.Equal(GameSession.BrokenText, r.Text()));
        s.Advance();
        Assert.False(s.IsBroken);
        Assert.NotEqual(SheepheadPhase.Idle, s.State.Phase);
    }

    /// <summary>A question that fails is a fault too, whether the screen, a key or a card asks it.</summary>
    [Theory]
    [InlineData("SH.Words.status")]
    [InlineData("SH.Words.hand")]
    [InlineData("SH.Words.who")]
    [InlineData("SH.Host.legal")]
    [InlineData("SH.View.forSeat")]
    public void A_fault_in_the_play_stops_the_table(string broken)
    {
        var (s, engine, speaker) = Stopped(SheepheadPhase.Play);
        var card = s.Hand.First(c => c.Playable);
        Break(engine, broken);
        switch (broken)
        {
            case "SH.Words.status": _ = s.Status; break;
            case "SH.Words.hand": s.Announcer.Request(s.Reviews.First(r => r.Key == 'h').Text()); break;
            case "SH.Words.who": s.Announcer.Request(s.Reviews.First(r => r.Key == 'w').Text()); break;
            default: s.Activate(card); _ = s.Hand; break;
        }
        AssertBrokenOnce(s, speaker);
    }

    [Theory]
    [InlineData("SH.Host.canDeal")]
    [InlineData("SH.Host.configure")]
    [InlineData("SH.Words.status")]
    public void A_fault_as_the_next_hand_is_dealt_stops_the_table(string broken)
    {
        var (s, engine, speaker) = Stopped(SheepheadPhase.HandOver);
        Break(engine, broken);
        s.Advance();
        _ = s.Status;
        AssertBrokenOnce(s, speaker);
    }

    [Fact]
    public void A_fault_at_the_end_of_a_hand_stops_the_table()
    {
        var (s, engine, speaker) = Stopped(SheepheadPhase.HandOver);
        Break(engine, "SH.Words.reveal");
        _ = s.TableLines;
        AssertBrokenOnce(s, speaker);
    }

    [Fact]
    public void The_computers_skill_can_change_between_hands()
    {
        var (s, engine, _) = Stopped(SheepheadPhase.HandOver);
        s.Settings.For(GameKind.Sheephead).Difficulty = Difficulty.Easy;
        s.Advance();
        Assert.Contains("\"difficulty\":\"easy\"", engine.Table.Save(), StringComparison.Ordinal);
    }
}
