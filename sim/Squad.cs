using System.Numerics;

namespace Resurgency.Sim;

/// <summary>
/// Lets bots act together. They call out who they see after a moment, share the ground around the point between them,
/// and answer a contact as a group: some keep firing at where it was last seen while others go around.
/// It only passes on what one of its members saw or heard.
/// </summary>
public sealed class Squad(BotStats stats, NavGrid nav, IWorld world, Random random)
{
    public readonly record struct Member(int Id, Bot Brain, Vector3 At);
    sealed class Sighting { public double First, Last = -100, Told = -100, Moved = -100, Tossed = -100, Screened = -100, Wondered = -100, Considered = -100; public Vector3 At; }

    const float Every = 0.4f;
    /// <summary>Working out a throw or a way around takes time, so only this many are asked at once. More get a turn at the next chance.</summary>
    const int Tries = 2;
    readonly Dictionary<int, Sighting> _seen = [];
    readonly Dictionary<int, Vector3> _posts = [];
    double _next;
    int _size;
    Vector3 _centre, _back = new(float.NaN);

    /// <summary>Someone standing in the ring brings everyone back to it.</summary>
    /// <param name="inside">How many stand in the ring; the rest cover it from around. More of them take a point sooner.</param>
    /// <param name="storm">A number for each attack on a held point, above 0. The bots gather around it first.</param>
    public void Step(double now, IReadOnlyList<Member> members, Vector3 centre, float radius, Vector3 threatFrom, bool pressed, int inside = 1, int storm = 0)
    {
        if (now < _next || members.Count == 0) return;
        _next = now + Every;
        // Called back before getting there.
        if (Vector3.Distance(centre, _back) > 0.5f) foreach (var m in members) m.Brain.Withdrawing = false;
        _back = new(float.NaN);
        _size = members.Count;
        if (storm == 0 || !Gather(now, members, centre, radius, storm)) Share(members, centre, radius, threatFrom, pressed, inside);
        foreach (var id in _seen.Where(s => now - s.Value.Last > 15).Select(s => s.Key).ToList()) _seen.Remove(id);
        foreach (var m in members)
            if (m.Brain.Sees is { } it)
            {
                if (!_seen.TryGetValue(it.Id, out var s)) _seen[it.Id] = s = new();
                if (now - s.Last > 4) s.First = now;
                (s.At, s.Last) = (it.At, now);
            }
        foreach (var (id, s) in _seen)
        {
            if (now - s.First < stats.CalloutS) continue;
            if (now - s.Last < 0.1 && now - s.Told > 1.2)
            {
                s.Told = now;
                var finder = members.FirstOrDefault(m => m.Brain.Sees?.Id == id);
                foreach (var m in members)
                    if (m.Id != finder.Id && Vector3.Distance(m.At, finder.At) < stats.CalloutM) m.Brain.Told(id, s.At + Fuzz(1.2f));
            }
            if (now - s.Last is > 1 and < 7 && now - s.Tossed > 12 && now - s.Considered > 2)
            {
                s.Considered = now;
                if (random.NextSingle() < stats.GrenadeChance) Throw(now, s, members);
            }
            // A friend in trouble with this person looking on is worth a smoke grenade.
            if (now - s.Last < 3 && now - s.Screened > 14 && now - s.Wondered > 3 && members.FirstOrDefault(m => m.Brain.Hiding && m.Brain.Target == id && !world.Ray(s.At, m.At + new Vector3(0, 1, 0)).Hit) is { Brain: not null } hurt)
            {
                s.Wondered = now;
                if (random.NextSingle() < stats.SmokeChance) Hide(now, s, hurt.At, members);
            }
            // One move per contact at a time.
            if (now - s.Last < 5 && now - s.Moved > 9 && !pressed && Vector3.Distance(s.At, centre) < stats.SightM) Move(now, id, s, members);
        }
    }

    /// <summary>Everyone leaves for another place, behind smoke if someone has it and the enemy was just seen.</summary>
    public void Withdraw(double now, IReadOnlyList<Member> members, Vector3 to, float radius)
    {
        if (members.Count == 0) return;
        if (!(Vector3.Distance(to, _back) <= 0.5f))
        {
            _back = to;
            foreach (var m in members) (m.Brain.Post, m.Brain.PostRadius, m.Brain.Withdrawing) = (to, radius, true);
            var last = _seen.Values.Where(s => now - s.Last < 8).MaxBy(s => s.Last);
            if (last is not null && random.NextSingle() < stats.SmokeChance) Hide(now, last, members.MinBy(m => Vector3.Distance(m.At, last.At)).At, members);
        }
    }

    readonly Dictionary<int, Vector3> _gather = [];
    int _storm;
    double _goAt;
    bool _opened;

    /// <summary>Spreads attackers over a few sides of the point, out of sight of it where possible. Returns false once it is time to go in.</summary>
    bool Gather(double now, IReadOnlyList<Member> members, Vector3 centre, float radius, int storm)
    {
        if (storm != _storm)
        {
            (_storm, _goAt) = (storm, now + stats.GatherS);
            _gather.Clear();
            _opened = false;
            _posts.Clear();
        }
        if (now >= _goAt) return false;
        var eye = centre + new Vector3(0, 1.6f, 0);
        var sides = Math.Clamp(members.Count / 2, 1, 3);
        foreach (var (m, i) in members.Select((m, i) => (m, i)).Where(x => !_gather.ContainsKey(x.m.Id)))
        {
            // Every side has a leader who picks the place; the others join them.
            if (i >= sides && _gather.Count >= sides)
            {
                var lead = _gather.Values.ElementAt(i % sides);
                _gather[m.Id] = nav.Around(lead, 4, 6, random, besideCover: false).Where(p => Vector3.Distance(p, centre) > radius + 4).DefaultIfEmpty(lead).First();
                continue;
            }
            var (best, most) = (m.At, float.MinValue);
            foreach (var spot in nav.Around(centre, radius + 17, 30, random, besideCover: true))
            {
                var far = Vector3.Distance(spot, centre);
                if (far < radius + 6) continue;
                var out1 = Vector3.Normalize((spot - centre) with { Y = 0 });
                // As far as possible from the sides already chosen, hidden, and not the long way around.
                var apart = _gather.Values.Select(g => 1 - Vector3.Dot(out1, Vector3.Normalize((g - centre) with { Y = 0 }))).DefaultIfEmpty(1).Min();
                var worth = apart * 1.5f + (world.Ray(eye, spot + new Vector3(0, 1.2f, 0)).Hit ? 1 : 0) - Vector3.Distance(spot, m.At) / 40;
                if (worth > most) (most, best) = (worth, spot);
            }
            _gather[m.Id] = best;
        }
        foreach (var m in members) (m.Brain.Post, m.Brain.PostRadius) = (_gather[m.Id], 2);
        // Two thirds of them in place is enough, and a fight already under way does not wait.
        if (members.Count(m => Vector3.Distance(m.At, _gather[m.Id]) < 4) * 3 >= members.Count * 2) _goAt = Math.Min(_goAt, now + 1);
        if (members.Any(m => m.Brain.Sees is not null || m.Brain.Hiding)) _goAt = Math.Min(_goAt, now + 1);
        // A frag into the point goes ahead of them.
        if (_goAt - now <= 1 && !_opened)
        {
            _opened = true;
            if (random.NextSingle() < stats.GrenadeChance) Throw(now, new Sighting { At = centre }, members);
        }
        return true;
    }

    Vector3 Fuzz(float size) => new((random.NextSingle() - 0.5f) * 2 * size, 0, (random.NextSingle() - 0.5f) * 2 * size);

    /// <summary>Gives everyone their own piece of ground: the first inside the ring, the rest apart from each other and able to see something.</summary>
    void Share(IReadOnlyList<Member> members, Vector3 centre, float radius, Vector3 threatFrom, bool pressed, int inside)
    {
        if (Vector3.Distance(centre, _centre) > 0.5f) { _posts.Clear(); _centre = centre; }
        foreach (var id in _posts.Keys.Where(id => members.All(m => m.Id != id)).ToList()) _posts.Remove(id);
        // When whoever stood in the ring has fallen, the nearest of the others steps in.
        for (int missing = Math.Min(inside, _posts.Count) - _posts.Values.Count(p => p == centre); missing > 0; missing--)
            _posts[members.Where(m => _posts.TryGetValue(m.Id, out var p) && p != centre).MinBy(m => Vector3.Distance(m.At, centre)).Id] = centre;
        foreach (var m in members)
        {
            if (!_posts.TryGetValue(m.Id, out var post)) _posts[m.Id] = post = _posts.Values.Count(p => p == centre) >= inside ? Pick(centre, radius, threatFrom) : centre;
            (m.Brain.Post, m.Brain.PostRadius) = pressed ? (centre, MathF.Max(0.5f, radius - 3)) : post == centre ? (centre, radius) : (post, 3);
        }
    }

    Vector3 Pick(Vector3 centre, float radius, Vector3 threatFrom)
    {
        var (best, most) = (centre, float.MinValue);
        foreach (var spot in nav.Around(centre, radius + stats.SpreadM * MathF.Max(1, MathF.Sqrt(_size / 6f)), 24, random, besideCover: true))
        {
            var apart = _posts.Values.Select(p => Vector3.Distance(p, spot)).DefaultIfEmpty(10).Min();
            var eye = spot + new Vector3(0, 1.6f, 0);
            var way = Vector3.Normalize((threatFrom - spot) with { Y = 0 });
            float view = 0;
            for (int i = -2; i <= 2; i++)
            {
                var a = i * 0.35f;
                var dir = new Vector3(way.X * MathF.Cos(a) - way.Z * MathF.Sin(a), 0, way.X * MathF.Sin(a) + way.Z * MathF.Cos(a));
                var hit = world.Ray(eye, eye + dir * 30);
                view += (hit.Hit ? Vector3.Distance(eye, hit.Point) : 30) / 30;
            }
            var worth = MathF.Min(apart, 9) / 9 * 2 + view / 5 * 1.5f + random.NextSingle() * 0.5f;
            if (worth > most) (most, best) = (worth, spot);
        }
        return best;
    }

    /// <summary>Someone has gone to ground: whoever can reach the place with a frag throws one, if no friend is near it.</summary>
    void Throw(double now, Sighting s, IReadOnlyList<Member> members)
    {
        var ground = s.At with { Y = 0.1f };
        foreach (var m in members.Where(m => m.Brain.Frag is not null && m.Brain.CanThrow && m.Brain.Sees is null).OrderBy(m => Vector3.Distance(m.At, s.At)).Where(m => Vector3.Distance(m.At, s.At) is > 8 and < 34).Take(Tries))
        {
            var (slot, grenade, eye) = m.Brain.Frag!.Value;
            var safe = grenade.Blast!.RadiusM;
            if (Vector3.Distance(m.At, ground) is var far && (far < safe + 1 || far > 34)) continue;
            if (Toss.Find(world, grenade, eye, ground, 3) is not { } plan) continue;
            if (members.Any(o => Vector3.Distance(o.At, plan.Lands) < safe * 0.75f)) continue;
            m.Brain.Throw(slot, plan);
            s.Tossed = now;
            return;
        }
    }

    void Move(double now, int id, Sighting s, IReadOnlyList<Member> members)
    {
        var free = members.Where(m => m.Brain.CanTakeOrders && m.Brain.Sees is null && Vector3.Distance(m.At, s.At) < 45).OrderBy(m => Vector3.Distance(m.At, s.At)).ToList();
        var watching = members.Where(m => m.Brain.Knows(id)).OrderBy(m => Vector3.Distance(m.At, s.At)).ToList();
        if (watching.Count == 0) return;
        // Whoever has it in view, or is closest, holds it there; the angle is measured from them.
        var holder = watching.FirstOrDefault(m => m.Brain.Sees?.Id == id) is { Brain: not null } looking ? looking : watching[0];
        var most = Math.Min(4, (int)MathF.Round(members.Count * stats.FlankShare));
        int sent = 0;
        Vector3? crossing = null;
        foreach (var m in free.Take(most + Tries))
        {
            if (sent >= most) break;
            if (m.Id == holder.Id || Way(m.At, holder.At, s.At) is not { } way) continue;
            m.Brain.GoAround(id, s.At, way);
            crossing ??= Exposed(way, s.At);
            sent++;
        }
        if (sent == 0) return;
        s.Moved = now;
        foreach (var m in watching.Where(m => !m.Brain.GoingAround).Take(Math.Max(2, members.Count / 6))) m.Brain.Pin(id, s.At, stats.PinS);
        if (crossing is { } open && now - s.Screened > 14 && random.NextSingle() < stats.SmokeChance) Hide(now, s, open, members);
    }

    /// <summary>The first open place on a way that the contact can look at.</summary>
    Vector3? Exposed(List<Vector3> way, Vector3 contact)
    {
        for (int i = 0; i < way.Count - 1; i++)
            if (Vector3.Distance(way[i], contact) > 9 && !world.Ray(contact, way[i] + new Vector3(0, 1.2f, 0)).Hit) return way[i];
        return null;
    }

    /// <summary>Puts smoke between a contact and a place, nearer the place, so that it hides whoever is there and not the way to the contact.</summary>
    void Hide(double now, Sighting s, Vector3 place, IReadOnlyList<Member> members)
    {
        var line = (s.At - place) with { Y = 0 };
        var length = line.Length();
        if (length < 9) return;
        var ground = (place + line / length * MathF.Min(6, length / 2)) with { Y = 0.1f };
        foreach (var m in members.Where(m => m.Brain.Screen is not null && m.Brain.CanThrow && m.Brain.Sees is null).OrderBy(m => Vector3.Distance(m.At, ground)).Take(Tries))
        {
            var (slot, grenade, eye) = m.Brain.Screen!.Value;
            if (Vector3.Distance(m.At, ground) > 30 || Toss.Find(world, grenade, eye, ground, 3) is not { } plan) continue;
            m.Brain.Throw(slot, plan);
            s.Screened = now;
            return;
        }
    }

    /// <summary>A way to a spot that sees the contact from the side, staying out of its view where possible.</summary>
    List<Vector3>? Way(Vector3 from, Vector3 holder, Vector3 contact)
    {
        var line = Vector3.Normalize((holder - contact) with { Y = 0 });
        var ground = contact with { Y = 0 };
        // Judged for each square metre, which is close enough and saves most of the work.
        var watched = new Dictionary<(int, int), bool>();
        bool Watched(Vector3 at) => watched.TryGetValue(((int)MathF.Floor(at.X), (int)MathF.Floor(at.Z)), out var w) ? w : watched[((int)MathF.Floor(at.X), (int)MathF.Floor(at.Z))] = !world.Ray(contact, at + new Vector3(0, 1.2f, 0)).Hit;
        foreach (var spot in nav.Around(ground, 17, 24, random, besideCover: true).Where(p => Vector3.Distance(p, ground) > 7).OrderBy(p => Vector3.Distance(p, from)))
        {
            // More than about 50 degrees to the side of the one who holds it.
            if (Vector3.Dot(Vector3.Normalize((spot - contact) with { Y = 0 }), line) > 0.64f) continue;
            if (world.Ray(spot + new Vector3(0, 1.6f, 0), contact).Hit) continue;
            if (nav.Path(from, spot, Watched) is { Count: > 0 } path) return NavGrid.Length(from, path) < 55 ? path : null;
        }
        return null;
    }
}
