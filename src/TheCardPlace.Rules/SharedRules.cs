using System.Reflection;
using System.Security.Cryptography;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;

namespace TheCardPlace.Rules;

/// <summary>
/// One table of one game, run by the shared JavaScript rules (web/&lt;game&gt;/js). Everything in
/// and out is JSON, exactly what web/shared/js/host.js describes. Not thread safe: use one
/// instance from one thread at a time. The apps choose computer moves on the UI thread, so
/// a slow <see cref="BotMove"/> holds up keys and the screen reader.
/// </summary>
public sealed class SharedRules
{
    private static readonly string[] Scripts = ["cards.js", "game.js", "ai.js", "view.js"];

    private readonly Engine _engine = new();
    private readonly ObjectInstance _host;

    /// <param name="game">The game's folder under web/, such as "hearts".</param>
    /// <param name="seed">A fixed seed for tests and demos; leave out for play.</param>
    /// <param name="random">Where the cards come from, 0 up to but not including 1. Left out, the system's generator.</param>
    public SharedRules(string game, int? seed = null, Func<double>? random = null)
    {
        foreach (var script in Scripts) Run($"{game}/{script}");
        if (Assembly.GetExecutingAssembly().GetManifestResourceInfo($"{game}/words.js") is not null) Run($"{game}/words.js");
        Run("shared/host.js");
        _host = _engine.Evaluate("SH.Host").AsObject();
        if (seed is { } s) Call("useSeed", s);
        else Call("useRandom", JsValue.FromObject(_engine, random ?? NextRandom));
    }

    /// <summary>
    /// Makes the table, without dealing. Occupants are "human", "bot" or "away", one per seat.
    /// Ask for <see cref="Events"/> from -1 afterwards.
    /// </summary>
    public void Create(string configJson, string? occupantsJson = null) =>
        Call("create", configJson, occupantsJson is null ? JsValue.Null : occupantsJson);

    public string Save() => Call("save").AsString();

    /// <summary>Brings a saved game back, and returns where to ask for <see cref="Events"/> from.</summary>
    public int Load(string json) => (int)Call("load", json).AsNumber();

    /// <summary>Changes who is in a chair: "human", "bot" or "away".</summary>
    public void Sit(int seat, string occupant) => Call("sit", seat, occupant);

    /// <summary>Changes some settings. The engine decides when each takes effect.</summary>
    public void Configure(string changesJson) => Call("configure", changesJson);

    /// <summary>The seat that must act, or -1 for nobody.</summary>
    public int SeatToAct => (int)Call("seatToAct").AsNumber();
    public bool CanDeal => Call("canDeal").AsBoolean();
    public bool IsOver => Call("isOver").AsBoolean();

    /// <summary>
    /// The engine's answer: {"ok":true}, or {"ok":false,"reason":"…"} with nothing changed. If it
    /// also has "fatal":true, the table is broken: drop it and load the last save.
    /// </summary>
    public string Apply(int seat, string actionJson) => Call("apply", seat, actionJson).AsString();

    /// <summary>
    /// Plays one computer move and returns the seat that moved, or -1 when nobody is on move.
    /// Throws if the seat on move is a person's.
    /// </summary>
    public int BotMove() => (int)Call("botMove").AsNumber();

    /// <summary>What the computer would do in a seat, as an action for <see cref="Apply"/>, or "null" when it is not on move.</summary>
    public string Decide(int seat) => Call("decide", seat).AsString();

    /// <summary>A review sentence or the status line, by its name in the game's words.js, such as "hand".</summary>
    public string Say(string which, int seat) => Call("say", which, seat).AsString();

    /// <summary>{"cards":[…],"refusals":{"5H":"why not"},"bids":[…]}: what a seat may do right now.</summary>
    public string Legal(int seat) => Call("legal", seat).AsString();

    /// <summary>What one seat may see. Draw the screen from this, never from <see cref="Save"/>.</summary>
    public string View(int seat) => Call("view", seat).AsString();

    /// <summary>
    /// {"events":[…],"next":n}: what one seat may hear after <paramref name="since"/> (-1 for
    /// everything). A position belongs to one table; don't keep it for the next.
    /// </summary>
    public string Events(int seat, int since) => Call("events", seat, since).AsString();

    /// <summary>Says something the whole table hears, such as that somebody left.</summary>
    public void Note(string words) => Call("note", words);

    /// <summary>The written record of the last hand as JSON text, or "null" where the game has none.</summary>
    public string Transcript(int seat) => Call("transcript", seat).AsString();

    /// <summary>For the conformance tests, which run a script of their own beside the rules.</summary>
    internal Engine Engine => _engine;

    private JsValue Call(string name, params JsValue[] arguments)
    {
        try
        {
            return _engine.Invoke(_host.Get(name), _host, arguments);
        }
        catch (JavaScriptException e)
        {
            throw new SharedRulesException(name, e.Message, e.JavaScriptStackTrace, e);
        }
    }

    private void Run(string resource)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)
            ?? throw new ArgumentException($"There are no shared rules called {resource}.");
        using var reader = new StreamReader(stream);
        _engine.Execute(reader.ReadToEnd(), resource);
    }

    /// <summary>53 random bits, from 0 up to but not including 1, as Math.random gives.</summary>
    private static double NextRandom()
    {
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        return (BitConverter.ToUInt64(bytes) >> 11) * (1.0 / (1UL << 53));
    }
}
