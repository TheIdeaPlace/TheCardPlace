using System.Text.Json;
using System.Text.Json.Serialization;
using TheCardPlace.Core;
using TheCardPlace.Rules;

namespace TheCardPlace.Play.Shared;

/// <summary>
/// A game run by the shared rules (web/&lt;game&gt;/js), for the table driver. It decides nothing.
/// It passes actions to the rules and, after each one, fills in the state from what the viewer's
/// seat may see: everyone else's hand is the right number of blank cards. The same view is what an
/// online table sends, so the screen can't come to depend on anything more.
///
/// One engine runs one table at a time: a new table replaces the one before it, and a state from
/// that one is refused. Each game adds how its state, settings and actions are written.
/// </summary>
public abstract class SharedEngine<TState, TAction> : IGameEngine<TState, TAction>
    where TState : class
    where TAction : class
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly Dictionary<string, Card> Cards = Card.FullDeck.ToDictionary(c => c.Id);

    private readonly string _game;
    private readonly Func<double>? _random;
    private RandomSource _rng = new();
    private SharedRules _rules = null!;
    private TState _state = null!;
    private int _heard;
    private LegalMoves? _legal;
    private string? _fault;

    /// <param name="game">The game's folder under web/.</param>
    /// <param name="viewer">The seat the state is drawn for.</param>
    /// <param name="random">For tests that need particular cards. Left out, the driver's generator is used.</param>
    protected SharedEngine(string game, int viewer, Func<double>? random)
    {
        _game = game;
        Viewer = viewer;
        _random = random;
    }

    protected int Viewer { get; }

    /// <inheritdoc/>
    public event Action<string>? Faulted;

    /// <summary>
    /// A question for the rules. They should always have an answer, so an exception means the table
    /// can't be trusted: it is reported once, and nothing more is asked of this table.
    /// </summary>
    protected T Ask<T>(Func<T> question, T otherwise)
    {
        if (_fault is not null) return otherwise;
        try { return question(); }
        catch (Exception ex)
        {
            _fault = ex.Message;
            Faulted?.Invoke(_fault);
            return otherwise;
        }
    }

    /// <summary>The table's rules, for tests that break them on purpose.</summary>
    internal SharedRules Table => _rules;

    /// <summary>Drops what was kept about this position, for the same tests.</summary>
    internal void Forget() => _legal = null;

    /// <param name="state">An empty state, which this engine keeps filled in from now on.</param>
    /// <param name="config">The settings, named as the game's JavaScript names them.</param>
    /// <param name="occupants">Who sits where, or null for a person in seat 0 and the computer in the rest.</param>
    protected TState Open(TState state, object config, IEnumerable<Occupant>? occupants = null)
    {
        var rules = new SharedRules(_game, random: _random ?? (() => _rng.NextUnit()));
        rules.Create(JsonSerializer.Serialize(config, Web), occupants is null ? null
            : JsonSerializer.Serialize(occupants.Select(o => o == Occupant.Human ? "human" : "bot")));
        _rules = rules;
        _heard = -1;
        _fault = null;
        _state = state;
        try { Refresh(); }
        catch (Exception ex)
        {
            // Whoever asked for the table still has the one before it, and the screen still asks about that.
            _fault = ex.Message;
            throw;
        }
        return state;
    }

    /// <summary>
    /// Plays the start of a throwaway game, so the first real table opens at once: the JavaScript
    /// engine is slow the first time it runs. Call it away from the UI thread.
    /// </summary>
    protected void Rehearse(TState state, TAction start)
    {
        var rng = new RandomSource();
        _rules.Sit(Viewer, "bot");
        Apply(state, Viewer, start, rng);
        for (var i = 0; i < 8 && SeatToAct(state) is int seat; i++) Apply(state, seat, Decide(state, seat, rng)!, rng);
        WhyNot(default);
        Say("status");
        Say("hand");
    }

    // ---- what each game adds ----

    /// <summary>Fills in a state from what a seat may see.</summary>
    protected abstract void Fill(TState state, int seat);
    protected abstract WireAction Write(TAction action);
    protected abstract TAction? Read(WireAction action);

    /// <summary>The kind of an event the game's JavaScript names its own way.</summary>
    protected virtual EventKind KindOf(string kind) => Enum.Parse<EventKind>(kind, ignoreCase: true);

    public abstract int Seats(TState state);
    public abstract Occupant OccupantOf(TState state, int seat);
    public abstract EventLog Log(TState state);
    public abstract bool PausesBefore(TState state, TAction action);

    // ---- what the table driver asks ----

    public int? SeatToAct(TState state)
    {
        if (_fault is not null) return null;
        Check(state);
        return Ask<int?>(() => _rules.SeatToAct is >= 0 and var seat ? seat : null, null);
    }

    public ActionResult Apply(TState state, int seat, TAction action, RandomSource rng)
    {
        Check(state);
        if (_fault is not null) return ActionResult.Faulted(_fault);
        _rng = rng;
        var answer = Parse<Answer>(_rules.Apply(seat, JsonSerializer.Serialize(Write(action), Web)));
        if (answer.Fatal) return ActionResult.Faulted(answer.Reason ?? "the game cannot continue");
        if (!answer.Ok) return ActionResult.Refused(answer.Reason ?? "that was refused");
        Refresh();
        return ActionResult.Ok;
    }

    public TAction? Decide(TState state, int seat, RandomSource rng)
    {
        Check(state);
        _rng = rng;
        return Parse<WireAction?>(_rules.Decide(seat)) is { } action ? Read(action) : null;
    }

    // ---- what the screen asks ----

    /// <summary>What the viewer may do now. Asked once for each position, and always through <see cref="Ask"/>.</summary>
    protected LegalMoves Legal => _legal ??= Parse<LegalMoves>(_rules.Legal(Viewer));

    /// <summary>Why the viewer can't play a card they hold, in the rule's words; null when they can.</summary>
    public string? WhyNot(Card card) =>
        Ask(() => Legal.Cards.Contains(card.Id) ? null : Legal.Refusals.GetValueOrDefault(card.Id, "not your turn"), null);

    public bool CanDeal => Ask(() => _rules.CanDeal, false);

    /// <summary>Changes some of the settings. The game decides when each takes effect.</summary>
    protected void Configure(object changes) => Ask(() =>
    {
        _rules.Configure(JsonSerializer.Serialize(changes, Web));
        return true;
    }, false);

    /// <summary>A review sentence or the status line for the viewer, by its name in words.js. Empty after a fault.</summary>
    public string Say(string which) => Ask(() => _rules.Say(which, Viewer), "");

    // ---- filling in the state ----

    private void Check(TState state)
    {
        if (!ReferenceEquals(state, _state)) throw new InvalidOperationException("that state is from another table");
    }

    private void Refresh()
    {
        _legal = null;
        Fill(_state, Viewer);
        var heard = Parse<Heard>(_rules.Events(Viewer, _heard));
        // All of them are read before any is kept, so one that can't be read loses none.
        var events = heard.Events.Select(e => (Kind: KindOf(e.Kind), e.Text, Seat: e.Seat ?? e.Player,
            Cards: e.Card is { } c ? new[] { CardOf(c) } : null)).ToList();
        _heard = heard.Next;
        // A "you" line was written for this seat alone.
        foreach (var e in events) Log(_state).Add(e.Kind, e.Text, e.Seat, e.Cards, e.Kind == EventKind.You ? Viewer : null);
    }

    // ---- the JSON, as view.js and host.js write it ----

    /// <summary>What a seat may see, as the game's own record.</summary>
    protected TView See<TView>(int seat) => Parse<TView>(_rules.View(seat));

    protected static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, Web)!;

    /// <summary>A card that can't be seen has no id, and becomes a blank one.</summary>
    protected static Card CardOf(WireCard card) => card.Id is { } id ? CardOf(id) : default;

    protected static Card CardOf(string id) =>
        Cards.TryGetValue(id, out var card) ? card : throw new JsonException($"there is no card {id}");

    /// <summary>The JavaScript says -1 for nobody.</summary>
    protected static int? Seat(int n) => n < 0 ? null : n;

    protected sealed record WireAction(string Type, string? Card = null, List<string>? Cards = null, int? Bid = null,
        string? Suit = null, bool? Alone = null);
    protected sealed record WireCard(string? Id);
    protected sealed record WirePlay(int Seat, WireCard Card);

    protected sealed record LegalMoves(HashSet<string> Cards, Dictionary<string, string> Refusals, JsonElement Bids);
    private sealed record Answer(bool Ok, string? Reason, bool Fatal);
    /// Some games call the seat "seat" and some "player".
    private sealed record WireEvent(string Kind, string Text, int? Seat, int? Player, string? Card);
    private sealed record Heard(List<WireEvent> Events, int Next);
}
