using System.Text.Json;
using TheCardPlace.Cribbage;
using TheCardPlace.Play.Shared;

namespace TheCardPlace.Play.Tests;

/// <summary>
/// The shared rules against the C# ones they replace: the same cards, the same moves, and every
/// spoken line, review sentence, refusal and computer choice compared. Goes when the C# rules go.
/// </summary>
public class SharedCribbageTests
{
    private enum Style { Computer, AnyLegal, OneBad }

    private sealed class Seen
    {
        public bool Tie, Skunk, Heels, Go, ThirtyOne, TooBig, WonInThePlay, WonInTheCount;
    }

    /// <summary>
    /// Both seats, every skill and both targets: with the computer's choices, then with any legal
    /// card, then with one player who throws and plays as badly as possible, to be skunked. Each
    /// table plays two games, the second to the other target.
    /// </summary>
    [Fact]
    public void Whole_games_match_the_old_engine_word_for_word()
    {
        var seen = new Seen();
        var seed = 0;
        foreach (var target in CribbageConfig.Targets)
            for (var viewer = 0; viewer < 2; viewer++)
            {
                foreach (var skill in Enum.GetValues<Difficulty>()) PlayBoth(++seed, viewer, target, skill, Style.Computer, seen);
                PlayBoth(++seed, viewer, target, Difficulty.Normal, Style.AnyLegal, seen);
                PlayBoth(++seed, viewer, target, Difficulty.Hard, Style.OneBad, seen);
            }
        Assert.True(seen.Tie, "no cut was tied, so that sentence was not compared");
        Assert.True(seen.Skunk, "nobody was skunked, so that sentence was not compared");
        Assert.True(seen.Heels, "no jack was turned up, so that line was not compared");
        Assert.True(seen.Go, "the viewer never had to say go, so those sentences were not compared");
        Assert.True(seen.ThirtyOne, "the count never reached thirty-one, so that line was not compared");
        Assert.True(seen.TooBig, "no card was ever too big to play, so that refusal was not compared");
        Assert.True(seen.WonInThePlay, "no game was won during the play");
        Assert.True(seen.WonInTheCount, "no game was won during the count");
    }

    private static void PlayBoth(int seed, int viewer, int target, Difficulty skill, Style style, Seen seen)
    {
        // "You" takes different verbs from a name.
        CribbageConfig Config() => new()
        {
            Names = seed % 3 == 0 ? ["You", "Ruth"] : ["Ann", "Bo"], TargetScore = target, Difficulty = skill,
        };
        var match = seed % 2 == 0 ? new CribbageMatch([2, 1], 4) : null;
        var old = CribbageGame.CreateGame(Config());
        if (match is not null)
        {
            old.GamesWon = [.. match.GamesWon];
            old.GameNumber = match.GameNumber;
        }
        var oldRng = new RandomSource((ulong)seed);
        var deal = new CribbageDealer(new RandomSource((ulong)seed));
        var shared = new SharedCribbageEngine(viewer, deal.Next);
        var now = shared.CreateTable(Config(), match);
        var rng = new RandomSource(1);
        var heard = 0;

        void Both(int seat, CribbageAction action)
        {
            var a = CribbageGame.ApplyAction(old, seat, action, oldRng);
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

            Assert.Equal(CribbageReview.Status(old, viewer), shared.Say("status"));
            Assert.Equal(CribbageReview.Prompt(old, viewer), shared.Say("prompt"));
            Assert.Equal(CribbageReview.Hand(old, viewer), shared.Say("hand"));
            Assert.Equal(CribbageReview.Play(old, viewer), shared.Say("play"));
            Assert.Equal(CribbageReview.LastCount(old, viewer), shared.Say("lastCount"));
            Assert.Equal(CribbageReview.Scores(old, viewer), shared.Say("scores"));
            Assert.Equal(CribbageReview.DealerAndCrib(old, viewer), shared.Say("crib"));
            Assert.Equal(CribbageReview.CountingAid(old, viewer), shared.Say("cardsPlayed"));
            Assert.Equal(CribbageReview.PlayOrder(old, viewer), shared.Say("playOrder"));
            Assert.Equal(CribbageReview.HandSummary(old, viewer), shared.Say("result"));
            Assert.Equal(CribbageReview.IdleReason(old, viewer), shared.Say("idle"));

            Assert.Equal(CribbageGame.SeatToAct(old), shared.SeatToAct(now));
            Assert.Equal(CribbageGame.CanDeal(old), shared.CanDeal);
            if (old.Phase == CribbagePhase.Play && old.Turn == viewer)
                foreach (var c in old.Players[viewer].Hand) Assert.Equal(CribbageGame.WhyNot(old, viewer, c), shared.WhyNot(c));

            // What the screen draws, apart from what this seat may not see.
            Assert.Equal(Drawn(old), Drawn(now));
            var over = old.Phase is CribbagePhase.RoundOver or CribbagePhase.GameOver;
            Assert.Equal(over || old.CountStage >= 3 ? old.Crib : Blank(old.Crib), now.Crib);
            for (var seat = 0; seat < 2; seat++)
            {
                var open = seat == viewer || over || old.Phase == CribbagePhase.Count;
                Assert.Equal(open ? old.Players[seat].Hand : Blank(old.Players[seat].Hand), now.Players[seat].Hand);
                Assert.Equal(open ? old.Players[seat].Kept : Blank(old.Players[seat].Kept), now.Players[seat].Kept);
                Assert.Equal(seat == viewer || over ? old.Discarded[seat] : old.Discarded[seat] is { } thrown ? Blank(thrown) : null, now.Discarded[seat]);
            }
        }

        Compare();
        Both(0, new CribbageAction.Start());
        var dice = new Random(seed);
        var games = 0;
        for (var guard = 0; guard < 5000; guard++)
        {
            Compare();
            Look(old, viewer, seen);
            if (old.Phase == CribbagePhase.GameOver && ++games == 2) break;
            if (CribbageGame.SeatToAct(old) is not int seat)
            {
                // The new target is set between hands as well, and must wait for the next game.
                var next = target == 121 ? 61 : 121;
                shared.Set(skill, next);
                Assert.Equal(CribbageReview.Scores(old, viewer), shared.Say("scores"));
                if (old.Phase == CribbagePhase.GameOver) old.Config.TargetScore = next;
                Both(0, new CribbageAction.NextHand());
                continue;
            }
            var choice = CribbageAI.Decide(old, seat, new RandomSource((ulong)guard))!;
            deal.Choosing = new RandomSource((ulong)guard);
            deal.Legal = CribbageGame.LegalPlays(old, seat).Count;
            Assert.Equal(Words(choice), Words(shared.Decide(now, seat, rng)!));
            deal.Choosing = null;

            if (dice.Next(4) == 0) Refused(old, seat, dice, Both);
            if (style == Style.AnyLegal) choice = Any(old, seat, dice) ?? choice;
            if (style == Style.OneBad && seat == 0) choice = Worst(old, seat) ?? choice;
            Both(seat, choice);
        }
        Assert.Equal(2, games);
    }

    private static void Look(CribbageState s, int viewer, Seen seen)
    {
        seen.Tie |= s.CutForDeal?.Tie == true;
        seen.Skunk |= s.Result?.Skunk is not null;
        seen.Heels |= s.Starter?.Rank == Rank.Jack;
        seen.ThirtyOne |= s.Log.Events.Any(e => e.Text.Contains("thirty-one for two", StringComparison.Ordinal));
        if (s.Phase == CribbagePhase.Play && s.Turn == viewer)
        {
            var legal = CribbageGame.LegalPlays(s, viewer).Count;
            seen.Go |= legal == 0;
            seen.TooBig |= legal < s.Players[viewer].Hand.Count;
        }
        if (s.Phase != CribbagePhase.GameOver) return;
        if (s.CountResults.Count == 0) seen.WonInThePlay = true;
        else seen.WonInTheCount = true;
    }

    /// <summary>Moves that must be refused, in the same words.</summary>
    private static void Refused(CribbageState s, int seat, Random dice, Action<int, CribbageAction> both)
    {
        var other = CribbageGame.Other(seat);
        var mine = s.Players[seat].Hand;
        both(seat, new CribbageAction.Start());
        both(seat, new CribbageAction.NextHand());
        if (s.Phase != CribbagePhase.CutForDeal) both(other, new CribbageAction.Cut());
        if (s.Phase != CribbagePhase.Discard) both(seat, new CribbageAction.Discard(mine.Take(2).ToList()));
        else
        {
            both(seat, new CribbageAction.Discard([mine[0]]));
            both(seat, new CribbageAction.Discard([mine[0], mine[0]]));
            both(seat, new CribbageAction.Discard([mine[0], s.Deck[0]]));
            if (s.HasDiscarded(other)) both(other, new CribbageAction.Discard(s.Players[other].Hand.Take(2).ToList()));
        }
        both(other, new CribbageAction.Go());
        both(other, new CribbageAction.Next());
        if (mine.Count == 0) return;
        both(other, new CribbageAction.Play(mine[0]));
        if (s.Phase != CribbagePhase.Play) return;
        if (CribbageGame.LegalPlays(s, seat).Count > 0) both(seat, new CribbageAction.Go());
        var bad = mine.Where(c => CribbageGame.WhyNot(s, seat, c) is not null).ToList();
        if (bad.Count > 0) both(seat, new CribbageAction.Play(bad[dice.Next(bad.Count)]));
        if (s.Players[seat].Played.Count > 0) both(seat, new CribbageAction.Play(s.Players[seat].Played[0]));
    }

    /// <summary>Any throw or card at all, or null where there is only one thing to do.</summary>
    private static CribbageAction? Any(CribbageState s, int seat, Random dice)
    {
        var from = s.Phase == CribbagePhase.Discard ? s.Players[seat].Hand : CribbageGame.LegalPlays(s, seat);
        if (from.Count == 0) return null;
        var first = dice.Next(from.Count);
        if (s.Phase != CribbagePhase.Discard) return new CribbageAction.Play(from[first]);
        return new CribbageAction.Discard([from[first], from[(first + 1 + dice.Next(from.Count - 1)) % from.Count]]);
    }

    /// <summary>The throw that keeps least, or the card that scores least.</summary>
    private static CribbageAction? Worst(CribbageState s, int seat)
    {
        var hand = s.Players[seat].Hand;
        if (s.Phase != CribbagePhase.Discard)
            return CribbageGame.LegalPlays(s, seat) is { Count: > 0 } legal
                ? new CribbageAction.Play(legal.MinBy(c => CribbageGame.PointsForPlay(s, c).Total)) : null;
        var throws = from a in hand from b in hand where a != b select new List<Card> { a, b };
        return new CribbageAction.Discard(throws.MinBy(t => CribbageScoring.QuickTotal(hand.Except(t).ToList(), null, false))!);
    }

    private static List<Card> Blank(List<Card> cards) => Enumerable.Repeat(default(Card), cards.Count).ToList();

    /// <summary>An action as text, because one with a list of cards compares by reference.</summary>
    private static string Words(CribbageAction a) => a switch
    {
        CribbageAction.Discard d => "discard " + string.Join(" ", d.Cards.Select(c => c.Id)),
        CribbageAction.Play p => "play " + p.Card.Id,
        _ => a.GetType().Name,
    };

    private static string Drawn(CribbageState s) => JsonSerializer.Serialize(new
    {
        s.Phase, s.Target, s.Dealer, s.HandNumber, s.Turn, s.GamesWon, s.GameNumber, s.IsGameOver, s.GameWinner,
        s.CutForDeal, s.Starter, s.Pile, s.RunStart, s.Count, s.GoSaid, s.LastPlayer, s.CountStage,
        Players = s.Players.Select(p => new { p.Index, p.Name, p.Occupant, p.Played, p.Score }),
        Counts = Counts(s.CountResults),
        Result = s.Result is { } r ? new { r.IsGameOver, r.Winner, r.Scores, r.Skunk, Counts = Counts(r.Counts) } : null,
        History = s.History.Select(h => new { h.HandNumber, h.GameNumber, h.Dealer, h.Starter, h.Scores, Counts = Counts(h.Result!.Counts) }),
    });

    private static IEnumerable<object> Counts(List<CribbageCountResult> counts) =>
        counts.Select(c => new { c.Who, c.Kind, c.Result.Total });

    /// <summary>Random numbers for the shared rules: a shuffle for each cut and each hand.</summary>
    private sealed class CribbageDealer(RandomSource rng)
    {
        private readonly SameDeal _deal = new(rng, Card.FullDeck, "CSHD", ranks: "A23456789TJQK");
        private RandomSource? _choosing;
        private bool _chance;

        /// <summary>Where the numbers come from while the computer is choosing.</summary>
        public RandomSource? Choosing { get => _choosing; set { _choosing = value; _chance = true; } }

        /// <summary>How many cards it is choosing between.</summary>
        public int Legal { get; set; }

        /// The first number decides whether it plays any card it can, and the second which.
        public double Next()
        {
            if (_choosing is null) return _deal.Next();
            if (!_chance) return (_choosing.NextInt(Legal) + 0.5) / Legal;
            _chance = false;
            return _choosing.NextUnit();
        }
    }

    [Fact]
    public void The_warm_up_runs() => SharedCribbageEngine.WarmUp();

    /// <summary>A table that has just been dealt, or has stopped for the player at a later phase.</summary>
    private static (CribbageSession Session, SharedCribbageEngine Engine, RecordingSpeaker Speaker) Stopped(CribbagePhase at)
    {
        var settings = Table.Settings(GameKind.Cribbage);
        var speaker = new RecordingSpeaker();
        var engine = new SharedCribbageEngine(0);
        var s = new CribbageSession(settings, new Announcer(settings.Announcements, speaker), engine, new RandomSource(5));
        s.Start();
        for (var guard = 0; guard < 200 && s.State.Phase != at; guard++)
        {
            switch (engine.Decide(s.State, 0, new RandomSource(1)))
            {
                case CribbageAction.Discard d:
                    foreach (var c in d.Cards) s.Activate(Table.CardIn(s, c));
                    s.Primary.Action();
                    break;
                case CribbageAction.Play p: s.Activate(Table.CardIn(s, p.Card)); break;
                default: s.Advance(); break;
            }
        }
        Assert.Equal(at, s.State.Phase);
        speaker.Spoken.Clear();
        return (s, engine, speaker);
    }

    private static void Break(SharedCribbageEngine engine, string function) =>
        engine.Table.Engine.Execute(function + " = function () { throw new Error('broken on purpose'); };");

    private static void AssertBrokenOnce(CribbageSession s, RecordingSpeaker speaker)
    {
        Assert.True(s.IsBroken);
        Assert.Single(speaker.Spoken, x => x.Text.Contains("fault", StringComparison.Ordinal));
        Assert.Equal(GameSession.BrokenText, s.Status);
        // Everything the screen draws and every key still answers.
        _ = (s.Hand, s.Seats, s.TableLines, s.TableNote, s.Scores, s.History, s.Secondary);
        Assert.All(s.Reviews, r => Assert.Equal(GameSession.BrokenText, r.Text()));
        s.Advance();
        Assert.False(s.IsBroken);
        Assert.Equal(CribbagePhase.CutForDeal, s.State.Phase);
    }

    /// <summary>A question that fails is a fault too, whether the screen, a key or a card asks it.</summary>
    [Theory]
    [InlineData("SH.Words.status")]
    [InlineData("SH.Words.hand")]
    [InlineData("SH.Words.crib")]
    [InlineData("SH.Host.legal")]
    [InlineData("SH.View.forSeat")]
    public void A_fault_in_the_play_stops_the_table(string broken)
    {
        var (s, engine, speaker) = Stopped(CribbagePhase.Play);
        var card = s.Hand.First(c => c.Playable);
        Break(engine, broken);
        switch (broken)
        {
            case "SH.Words.status": _ = s.Status; break;
            case "SH.Words.hand": s.Announcer.Request(s.Reviews.First(r => r.Key == 'h').Text()); break;
            case "SH.Words.crib": s.Announcer.Request(s.Reviews.First(r => r.Key == 'p').Text()); break;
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
        var (s, engine, speaker) = Stopped(CribbagePhase.RoundOver);
        Break(engine, broken);
        s.Advance();
        _ = s.Status;
        AssertBrokenOnce(s, speaker);
    }

    [Fact]
    public void The_computers_skill_can_change_between_hands()
    {
        var (s, engine, _) = Stopped(CribbagePhase.RoundOver);
        s.Settings.For(GameKind.Cribbage).Difficulty = Difficulty.Easy;
        s.Advance();
        Assert.Contains("\"difficulty\":\"easy\"", engine.Table.Save(), StringComparison.Ordinal);
    }

    /// <summary>Changed in the settings part way through a game, the target waits for the next one.</summary>
    [Fact]
    public void A_new_target_waits_for_the_next_game()
    {
        var (s, _, _) = Stopped(CribbagePhase.RoundOver);
        Assert.Equal(121, s.State.Target);
        s.Settings.For(GameKind.Cribbage).Rules[CribbageRules.Target.Key] = "61";
        s.Advance();
        Assert.Equal(121, s.State.Target);
        Assert.Contains("playing to 121.", s.Reviews.First(r => r.Key == 's').Text(), StringComparison.Ordinal);
    }
}
