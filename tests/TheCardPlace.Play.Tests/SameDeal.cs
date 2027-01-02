namespace TheCardPlace.Play.Tests;

/// <summary>
/// Gives the shared rules the random numbers that make them deal what the C# rules would from the
/// same generator. The two turn a number into a card differently, so the same numbers would not.
/// </summary>
/// <param name="pack">The pack the C# rules shuffle.</param>
/// <param name="suits">The order of the suits in the pack the shared rules shuffle.</param>
/// <param name="ranks">The order of the ranks in it.</param>
/// <param name="dealerSeats">For a game that draws its first dealer after the first shuffle, how many seats.</param>
internal sealed class SameDeal(RandomSource rng, IEnumerable<Card> pack, string suits, int dealerSeats = 0,
    string ranks = "AKQJT98765432")
{
    private readonly List<Card> _pack = pack.ToList();
    private readonly Queue<double> _numbers = new();
    private int _dealerSeats = dealerSeats;

    public double Next()
    {
        if (_numbers.Count == 0)
        {
            var want = _pack.Shuffled(rng);
            var theirs = (from s in suits from r in ranks let id = $"{r}{s}" where _pack.Any(c => c.Id == id) select id).ToList();
            for (var i = theirs.Count - 1; i > 0; i--)
            {
                var j = theirs.IndexOf(want[i].Id);
                (theirs[i], theirs[j]) = (theirs[j], theirs[i]);
                _numbers.Enqueue((j + 0.5) / (i + 1));
            }
            if (_dealerSeats > 0) _numbers.Enqueue((rng.NextInt(_dealerSeats) + 0.5) / _dealerSeats);
            _dealerSeats = 0;
        }
        return _numbers.Dequeue();
    }
}
