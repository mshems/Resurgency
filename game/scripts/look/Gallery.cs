using Godot;
using Resurgency.Sim;

namespace Resurgency.Game;

/// <summary>
/// Poses the same scenes in whichever look is chosen and saves pictures, to compare looks fairly:
/// godot --path game -- --gallery --look day --out /tmp/shots [--only street]
/// </summary>
public partial class Gallery(Main game) : Node
{
    sealed record Person(Vector3 At, float Facing, bool Foe, float Aim = 1, Stance Stance = Stance.Stand, float Stride = 0, float Pace = 0, float Slant = 0, float Lowered = 0, float Reload = 0, float Dead = 0);
    sealed record Scene(string Name, Vector3 Eye, Vector3 Target, float Aim, Person[] People, float Fov = 60, bool Gun = true);

    static readonly Scene[] Scenes =
    [
        new("street", new(-1.5f, 1.62f, 30.5f), new(1.2f, 1.55f, 0), 0,
            [new(new(1.9f, 0, 26.5f), 0.1f, false, 0.4f, Stance.Stand, 1, 2.5f), new(new(-4.4f, 0, 15.6f), Mathf.Pi - 0.15f, true), new(new(3.2f, 0, 9.5f), Mathf.Pi, true, 0, Stance.Stand, 2, 3)]),
        new("square", new(-3.6f, 1.6f, 7.6f), new(9, 1.15f, -4), 0,
            [new(new(3.1f, 0, 1.2f), 2.2f, true, 1, Stance.Stand, 2, 1), new(new(11.6f, 0, -2.6f), 1.9f, true, 1, Stance.Crouch), new(new(-0.5f, 0, 4.9f), -0.7f, false, 1, Stance.Crouch)]),
        new("teahouse", new(-18.6f, 1.6f, 24.6f), new(-9.4f, 1.3f, 16.5f), 0,
            [new(new(-9.5f, 0, 18.8f), 2.1f, true, 1, Stance.Stand, 1, 1), new(new(-15.4f, 0, 23.4f), -0.85f, false, 1, Stance.Crouch)]),
        new("people", new(-4.3f, 1.5f, 30.6f), new(-4.75f, 1.02f, 27), 0,
            [new(new(-4.15f, 0, 27.5f), Mathf.Pi + 0.3f, false, 0.15f), new(new(-5.75f, 0, 27.3f), Mathf.Pi - 0.45f, true, 0.2f)], 45, false),
        new("postoffice", new(-9.6f, 1.6f, -19.2f), new(2.5f, 1.2f, -29.5f), 0,
            [new(new(-2.2f, 0, -25.6f), 2.4f, true, 1), new(new(-6.9f, 0, -21.6f), -0.7f, false, 1, Stance.Crouch)]),
        new("aim", new(-3.2f, 1.6f, 21.5f), new(3.2f, 1.25f, 9.5f), 1, [new(new(3.2f, 0, 9.5f), Mathf.Pi - 0.4f, true, 1, Stance.Stand, 2, 2)]),
        // A blast, rounds landing and the weapon firing.
        new("fight", new(-0.4f, 1.6f, 13.8f), new(3.4f, 1.3f, 2), 0.0f,
            [new(new(8.8f, 0, 5.4f), Mathf.Pi - 1.1f + Mathf.Pi / 2, true, 1), new(new(1.9f, 0, 9.7f), 0.1f, false, 1, Stance.Crouch), new(new(-3.4f, 0, 3.6f), Mathf.Pi + 0.2f, true, 1)]),
        // Only for counting: everyone on the map at once, all in view.
        new("depot", new(-15, 1.6f, 37), new(4, 1.3f, 8), 0, [new(new(-9.5f, 0, 31), 0.2f, false, 1), new(new(-2, 0, 17), Mathf.Pi, true, 1)]),
        new("crowd", new(4, 1.6f, 13.2f), new(4, 1, 0), 0,
            [.. Enumerable.Range(0, 32).Select(i => new Person(new(-5 + i % 8 * 2.6f, 0, 9.5f - i / 8 * 4.3f), i, i % 4 != 0, 1, Stance.Stand, i, 2))]),
        new("soldiers", new(-1.2f, 1.45f, 29.1f), new(-1.2f, 1.0f, 26), 0, [.. Enumerable.Range(0, 4).Select(i => new Person(new(-2.55f + i * 0.9f, 0, 26.6f), Mathf.Pi + (i - 1.5f) * -0.35f, false, i % 2, i == 2 ? Stance.Crouch : Stance.Stand))], 48, false),
        new("fighters", new(-1.2f, 1.45f, 29.1f), new(-1.2f, 1.0f, 26), 0, [.. Enumerable.Range(0, 4).Select(i => new Person(new(-2.55f + i * 0.9f, 0, 26.6f), Mathf.Pi + (i - 1.5f) * -0.35f, true, i % 2, i == 2 ? Stance.Crouch : Stance.Stand))], 48, false),
        new("backs", new(-1.2f, 1.45f, 29.1f), new(-1.2f, 1.0f, 26), 0, [.. Enumerable.Range(0, 4).Select(i => new Person(new(-2.55f + i * 0.9f, 0, 26.6f), 0.5f, i > 1, 0.3f, Stance.Stand, i, 3))], 48, false),
        // One walk cycle each, to check how bodies move.
        new("walk", new(-1.2f, 1.2f, 30.9f), new(-1.2f, 0.95f, 26), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(-4.55f + i * 0.95f, 0, 26.6f), -Mathf.Pi / 2, i % 2 == 1, 1, Stance.Stand, i * Mathf.Tau / 8, 2.2f, 0, 0))], 42, false),
        new("sprint", new(-1.2f, 1.2f, 30.9f), new(-1.2f, 0.95f, 26), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(-4.55f + i * 0.95f, 0, 26.6f), -Mathf.Pi / 2, i % 2 == 1, 0, Stance.Stand, i * Mathf.Tau / 8, 5.6f, 0, 1))], 42, false),
        new("jog", new(-1.2f, 1.2f, 30.9f), new(-1.2f, 0.95f, 26), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(-4.55f + i * 0.95f, 0, 26.6f), -Mathf.Pi / 2, i % 2 == 1, 0, Stance.Stand, i * Mathf.Tau / 8, 4.4f, 0, 0))], 42, false),
        new("strafe", new(-1.2f, 1.2f, 30.9f), new(-1.2f, 0.95f, 26), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(-4.55f + i * 0.95f, 0, 26.6f), Mathf.Pi, i % 2 == 1, 1, Stance.Stand, i * Mathf.Tau / 8, 2.5f, Mathf.Pi / 2, 0))], 42, false),
        new("sneak", new(-1.2f, 1.2f, 30.9f), new(-1.2f, 0.95f, 26), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(-4.55f + i * 0.95f, 0, 26.6f), -Mathf.Pi / 2, i % 2 == 1, 1, Stance.Crouch, i * Mathf.Tau / 8, 1.4f, 0, 0))], 42, false),
        new("turning", new(-1.2f, 1.2f, 30.9f), new(-1.2f, 0.95f, 26), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(-4.55f + i * 0.95f, 0, 26.6f), Mathf.Pi + i * Mathf.Pi / 28, i % 2 == 1, 1, Stance.Stand, i * Mathf.Tau / 8, 0, 0, 0))], 42, false),
        new("retreat", new(-1.2f, 1.2f, 30.9f), new(-1.2f, 0.95f, 26), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(-4.55f + i * 0.95f, 0, 26.6f), -Mathf.Pi / 2, i % 2 == 1, 1, Stance.Stand, i * Mathf.Tau / 8, 2.2f, Mathf.Pi, 0))], 42, false),
        new("falling", new(-1.2f, 1.2f, 30.9f), new(-1.2f, 0.95f, 26), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(-4.55f + i * 0.95f, 0, 26.6f), -Mathf.Pi / 2, i % 2 == 1, 1, Stance.Stand, 1, i < 4 ? 0 : 3, 0, 0, 0, 0.12f + i % 4 * 0.3f))], 42, false),
        new("fallen", new(3.5f, 4.2f, 14.5f), new(3.5f, 0, 9.6f), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(0.2f + i % 4 * 2.3f, 0, 11.4f - i / 4 * 2.6f), i * 0.8f, i % 2 == 1, 1, Stance.Stand, i, i < 4 ? 0 : 3, 0, 0, 0, 3))], 60, false),
        new("reloading", new(-1.2f, 1.2f, 30.9f), new(-1.2f, 0.95f, 26), 0, [.. Enumerable.Range(0, 8).Select(i => new Person(new(-4.55f + i * 0.95f, 0, 26.6f), Mathf.Pi + 0.6f, i % 2 == 1, 0, Stance.Stand, 0, 0, 0, 0, 0.06f + i * 0.125f))], 42, false),
        new("prone", new(-1.2f, 1.6f, 30.9f), new(-1.2f, 0.4f, 26), 0, [.. Enumerable.Range(0, 4).Select(i => new Person(new(-4.2f + i * 2.1f, 0, 26.6f), -Mathf.Pi / 2 - 0.4f, i % 2 == 1, 1, Stance.Prone, i * 1.6f, i * 0.4f))], 42, false),
        new("harbor", new(0.6f, 1.6f, 59), new(-3, 2.6f, 10), 0, [new(new(-5.5f, 0, 45.5f), 0.2f, false, 1), new(new(3.4f, 0, 37), Mathf.Pi, true, 1)], 70),
        new("harbor_crane", new(-10.5f, 1.6f, 10.8f), new(3, 3.2f, -4), 0, [new(new(-4.4f, 0, 5), 0.6f, false, 1, Stance.Crouch), new(new(8.4f, 0, -1.5f), 2, true, 1)], 70),
        new("harbor_lorry", new(7.6f, 1.6f, 36.5f), new(15, 1, 41.5f), 0, [], 60),
        new("harbor_shed", new(-30.5f, 1.6f, 28.4f), new(-14, 1.5f, 15), 0, [new(new(-23, 0, 21), 2, true, 1)], 65),
        new("district_start", new(-17.2f, 1.6f, 103.5f), new(-15.5f, 2.9f, 60), 0, [new(new(-15.9f, 0, 98.6f), 0.15f, false, 0.4f, Stance.Stand, 1, 2.5f), new(new(-19.6f, 0, 95.5f), -0.2f, false, 1, Stance.Crouch), new(new(-16.8f, 0, 74.3f), Mathf.Pi, true, 1)], 68),
        new("district_square", new(19.4f, 1.6f, 49.8f), new(-3, 4.6f, 27), 0, [new(new(14.4f, 0, 43.4f), 0.7f, false, 1, Stance.Stand, 1, 2), new(new(-0.5f, 0, 37.2f), -2.3f, true, 1)], 70),
        new("district_souk", new(-62.6f, 1.6f, 83), new(-63.1f, 1.7f, 40), 0, [new(new(-63.5f, 0, 77.4f), 0.1f, false, 1, Stance.Stand, 1, 2), new(new(-62.3f, 0, 57), Mathf.Pi, true, 1)], 70),
        new("district_hotel", new(-27, 1.6f, 61.5f), new(-37, 1.3f, 70), 0, [new(new(-33.5f, 0, 66.2f), 0.9f, false, 1)], 75),
        new("district_roof", new(-31, 11.2f, 58.5f), new(6, 1, 18), 0, [new(new(-27, 9.6f, 57.5f), -0.9f, false, 1, Stance.Crouch)], 70),
        new("district_khan", new(-9.5f, 1.6f, -31.5f), new(-19, 2.9f, -47), 0, [new(new(-13.4f, 0, -36.9f), 0.6f, false, 1, Stance.Crouch), new(new(-20, 3.4f, -49.6f), Mathf.Pi - 0.5f, true, 1)], 75),
        new("district_canal", new(-38, -1, -13.4f), new(14, 0.4f, -15), 0, [new(new(-33.5f, -2.6f, -13), -1.5f, false, 1), new(new(-2, -2.6f, -13.5f), 1.6f, true, 1)], 70),
        new("district_fuel", new(27.5f, 1.6f, 70.5f), new(10, 2.2f, 86), 0, [new(new(21.8f, 0, 75.2f), 0.8f, false, 1, Stance.Crouch), new(new(9.5f, 0, 81.5f), -2.4f, true, 1)], 70),
        new("district_governor", new(13, 5.2f, -76.2f), new(14.5f, 8, -101), 0, [new(new(16.2f, 3.6f, -81.3f), 0.1f, false, 1, Stance.Crouch), new(new(9, 3.78f, -96.8f), Mathf.Pi, true, 1)], 72),
        new("district_steps", new(13.5f, 5.2f, -64.5f), new(4, 1.5f, 10), 0, [new(new(11, 3.6f, -63.4f), Mathf.Pi, false, 1)], 72),
        new("district_depot", new(54.5f, 1.6f, 76.5f), new(74, 2.2f, 94), 0, [new(new(59.5f, 0, 79.4f), -2.4f, false, 1)], 74),
        new("district_flats", new(36.5f, 4.8f, 29), new(18, 1.2f, 25.5f), 0, [new(new(30.2f, 3.2f, 28.8f), 1.5f, false, 1, Stance.Crouch)], 74),
        new("district_gardens", new(70.5f, 1.6f, 30), new(84, 2, 12), 0, [], 72),
        new("district_air", new(-66, 48, 118), new(2, 0, 8), 0, [], 62, false),
    ];

    public override async void _Ready()
    {
        try { await Run(); } catch (Exception e) { GD.PrintErr(e); }
        GetTree().Quit();
    }

    /// <summary>A walk from the street, across the square and into the post office, for --write-movie.</summary>
    async Task Tour(Camera3D eye, Node3D place, Kit kit, Rules rules)
    {
        game.ShowPlace(rules.Map);
        int id = 1;
        foreach (var p in new Person[]
        {
            new(new(3.9f, 0, 24.5f), 0.2f, false), new(new(-4.2f, 0, 14.8f), 0.4f, false, 1, Stance.Crouch), new(new(-3.2f, 0, 3.6f), Mathf.Pi - 0.5f, true), new(new(6, 0, 3.4f), 2.6f, true, 1, Stance.Crouch),
            new(new(13.2f, 0, -0.5f), 2.1f, true), new(new(11.5f, 0, -13.6f), 2.9f, true, 0.3f), new(new(-5.5f, 0, -25.2f), 3.9f, true), new(new(1.4f, 0, -26.8f), 3.4f, true, 0.2f),
        })
        {
            var figure = new Figure(id++, kit, p.Foe ? 2 : 0);
            place.AddChild(figure);
            figure.Show(new Pose { Position = p.At.N(), Yaw = p.Facing, Height = p.Stance == Stance.Crouch ? kit.Movement.CrouchHeight : kit.Movement.StandHeight, Aim = p.Aim, Grounded = true }, true, kit, 0.016f);
        }
        var path = new Curve3D();
        Vector3[] stops = [new(-1.5f, 1.7f, 30.5f), new(1.3f, 1.7f, 25), new(1.8f, 1.7f, 19), new(3.05f, 1.7f, 12), new(3, 1.7f, 6), new(4.4f, 1.7f, 0), new(6.4f, 1.7f, -5.5f), new(7.5f, 1.65f, -11.5f), new(7.9f, 1.6f, -17.8f), new(6, 1.6f, -22), new(2.6f, 1.6f, -22.2f), new(0.4f, 1.6f, -22.4f), new(-0.6f, 1.6f, -22.6f), new(-6, 1.3f, -28)];
        for (int i = 0; i < stops.Length; i++)
        {
            var way = (stops[Math.Min(i + 1, stops.Length - 1)] - stops[Math.Max(i - 1, 0)]) / 6;
            path.AddPoint(stops[i], -way, way);
        }
        const float seconds = 15;
        float all = path.GetBakedLength() - 7;
        var look = path.SampleBaked(5);
        double time = 0;
        foreach (var child in eye.GetChildren()) ((Node3D)child).Visible = false;
        while (time < seconds)
        {
            float t = (float)(time / seconds), at = all * (t < 0.08f ? t * t / 0.16f : t > 0.92f ? 0.92f - (1 - t) * (1 - t) / 0.16f + 0.0f : t - 0.04f) / 0.92f;
            eye.Position = path.SampleBaked(at);
            look = look.Lerp(path.SampleBaked(at + 6), 0.12f);
            eye.LookAt(look);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            time += GetProcessDeltaTime();
        }
    }

    /// <summary>Slow camera moves through the district, one for each number after --flight, for --write-movie.</summary>
    async Task Flight(Camera3D eye, Node3D place, Kit kit, Rules rules, int shot)
    {
        game.ShowPlace(Rules.Build(rules.Store, "match.district").Map);
        foreach (var child in eye.GetChildren()) ((Node3D)child).Visible = false;
        var (from, to, look, last, fov) = new (Vector3, Vector3, Vector3, Vector3, float)[]
        {
            (new(-58, 30, 100), new(-44, 19, 78), new(0, 4, 20), new(-1, 7, 24), 60),                   // over the roofs toward the tower
            (new(-17.4f, 1.5f, 104), new(-17.6f, 1.7f, 92), new(-15.5f, 3.4f, 60), new(-16, 3, 55), 66),  // up the boulevard
            (new(-62.9f, 1.6f, 84), new(-63.2f, 1.6f, 70), new(-63, 1.7f, 40), new(-63, 1.7f, 30), 70),   // through the covered market
            (new(20, 1.1f, 48), new(11, 1.9f, 45.5f), new(-3, 6, 27), new(-3, 4, 28), 68),                // the square
            (new(-9, 1.5f, -31), new(-12.5f, 1.7f, -34.5f), new(-19, 3, -47), new(-20, 3.4f, -48), 74),    // the khan
            (new(54.5f, 1.5f, 76.5f), new(60, 1.9f, 78.5f), new(74, 2.4f, 94), new(78, 2, 90), 72),        // the bus depot
            (new(-44, -1.3f, -13), new(-31, -0.9f, -14), new(14, 0.4f, -15), new(14, 0.8f, -14), 68),      // the canal
            (new(13.5f, 5, -75.5f), new(13.8f, 5.6f, -82.5f), new(14, 7, -101), new(14, 7.4f, -101), 68), // the governor's house
        }[shot];
        int id = 1;
        foreach (var p in Scenes.First(s => s.Name == new[] { "district_roof", "district_start", "district_souk", "district_square", "district_khan", "district_depot", "district_canal", "district_governor" }[shot]).People)
        {
            var figure = new Figure(id++, kit, p.Foe ? 2 : 0);
            place.AddChild(figure);
            figure.Show(new Pose { Position = p.At.N(), Yaw = p.Facing, Height = p.Stance == Stance.Crouch ? kit.Movement.CrouchHeight : kit.Movement.StandHeight, Aim = p.Aim, Grounded = true }, true, kit, 0.016f);
        }
        eye.Fov = fov;
        for (double time = 0; time < 4.5; time += GetProcessDeltaTime())
        {
            float t = (float)time / 4.5f; t = t * 0.85f + 0.15f * (t * t * (3 - 2 * t));
            eye.Position = from.Lerp(to, t);
            eye.LookAt(look.Lerp(last, t));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    /// <summary>People and weapons in motion, for --write-movie: passing, steps, falling, throwing, moving or hands.</summary>
    async Task Moves(Camera3D eye, Node3D place, GunView gun, Kit kit, Rules rules, string shot)
    {
        if (OS.GetCmdlineUserArgs().Contains("--bare")) Bare(place); else game.ShowPlace(rules.Map);
        gun.Visible = shot is "hands" or "handling";
        var m = kit.Movement;
        const float dt = 1 / 30f;
        async Task Frame() => await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await Frame();
        if (shot == "handling") { await Handling(eye, place, gun, kit, Frame); return; }
        if (shot == "hands")
        {
            (eye.Position, eye.Fov) = (new(-3.4f, 1.6f, 12.5f), 74);
            var p = PlayerState.Spawn(eye.Position.N(), m);
            p.Grounded = true;
            var g = Arms.Fresh(kit).Primary;
            gun.Settle(p);
            float shotAt = 0, yaw = 0;
            static float Toward(float at, float to, float by) => Mathf.MoveToward(at, to, by);
            for (float t = 0; t < 12.5f; t += dt)
            {
                // Stand and look round, walk, aim, fire a burst, reload an empty gun, then run.
                bool aim = t is > 3.2f and < 5.6f, fire = t is > 4 and < 4.75f, run = t > 9.9f;
                float pace = t is > 1.6f and < 3.4f ? 2.4f : run ? 5.4f : 0;
                p.Velocity = p.Velocity with { X = 0, Z = Toward(p.Velocity.Z, -pace, dt * 12) };
                p.Stride = (p.Stride + Movement.StrideRate(p.Speed) * dt) % Mathf.Tau;
                eye.Position += new Vector3(0, 0, p.Velocity.Z * dt);
                p.Position = eye.Position.N();
                yaw = 0.16f * Mathf.Sin(Mathf.Clamp(t - 0.3f, 0, 1.3f) / 1.3f * Mathf.Tau);
                eye.Rotation = new(-0.03f, yaw, 0);
                g.Aim = Toward(g.Aim, aim ? 1 : 0, dt / 0.28f);
                g.Lowered = Toward(g.Lowered, run ? 1 : 0, dt / 0.3f);
                if (fire && t > shotAt) { gun.Fired(kit); Effects.Case(place, gun.Gun, Style.Now!); shotAt = t + 60f / kit.Weapon.RoundsPerMinute; }
                if (t > 4.7f && t < 5.9f) g.Rounds = 0;
                g.Reload = t is > 6 and < 9.4f ? (t - 6) / 3.4f : 0;
                gun.Show(g, p, kit, new(yaw, -0.03f), dt);
                await Frame();
            }
            return;
        }
        (eye.Position, eye.Fov) = shot != "falling" ? (new Vector3(-1.2f, 1.35f, 31.5f), 48f) : (new Vector3(-1.2f, 1.6f, 31.6f), 44f);
        eye.LookAt(shot != "falling" ? new(-1.2f, 0.95f, 26) : new(-1.2f, 0.7f, 26));
        var people = new List<(Figure Figure, Pose Pose, float Start)>();
        var walkers = new List<Walker>();
        void Add(Vector3 at, float facing, bool foe, float pace, float slant = 0, float height = 0, float aim = 1, float lowered = 0, float start = 0)
        {
            var figure = new Figure(people.Count, kit, foe ? 2 : 0);
            place.AddChild(figure);
            walkers.Add(new());
            var way = new Vector3(-Mathf.Sin(facing + slant), 0, -Mathf.Cos(facing + slant));
            people.Add((figure, new Pose { Position = at.N(), Yaw = facing, Height = height == 0 ? m.StandHeight : height, Aim = aim, Lowered = lowered, Grounded = true, Velocity = (way * pace).N(), Stride = people.Count * 1.3f }, start));
        }
        if (shot.StartsWith("follow")) { await Follow(eye, place, kit, shot, Frame); return; }
        if (shot.StartsWith("falls")) { await Falls(eye, place, kit, shot, Frame); return; }
        if (shot is "throwing" or "moving") { await Act(eye, place, kit, shot, Frame); return; }
        bool walking = shot is "passing" or "steps";
        if (shot == "steps")
        {
            // Left and right with the weapon up, straight back, back in a crouch, and slanting back at a jog.
            const float right = -Mathf.Pi / 2;
            Add(new(1.6f, 0, 27.3f), Mathf.Pi, false, 1.9f, right);
            Add(new(-4.4f, 0, 26.2f), Mathf.Pi, true, 1.9f, -right);
            Add(new(2.4f, 0, 25.2f), right, false, 1.8f, Mathf.Pi);
            Add(new(-0.4f, 0, 24.2f), -right, true, 1.3f, Mathf.Pi, m.CrouchHeight);
            Add(new(4.6f, 0, 26.0f), right - 0.4f, true, 2.9f, Mathf.Pi - 0.4f, 0, 0.5f);
        }
        else if (shot == "passing")
        {
            const float right = -Mathf.Pi / 2;
            Add(new(-5.2f, 0, 26.4f), right, false, 1.9f);
            Add(new(-6.6f, 0, 27.3f), right, false, 1.9f, 0, m.CrouchHeight);
            Add(new(-14.5f, 0, 25.4f), right, false, 5.4f, 0, 0, 0, 1, 0);
            Add(new(4.4f, 0, 27.0f), Mathf.Pi, true, 2.1f, -Mathf.Pi / 2);
            Add(new(9.5f, 0, 25.9f), -right, true, 4.4f, 0, 0, 0);
        }
        else for (int i = 0; i < 5; i++) Add(new(-4.4f + i * 1.6f + (i == 4 ? 1.6f : 0), 0, i == 4 ? 25.2f : 26.4f + i % 2 * 0.5f), i == 4 ? Mathf.Pi / 2 : Mathf.Pi + (i - 2) * 0.3f, i % 2 == 1, i == 4 ? 4.6f : 0, 0, i == 2 ? m.CrouchHeight : 0, 1, 0, i == 4 ? 1 : 0.5f + i * 0.4f);
        for (float t = 0; t < (shot == "passing" ? 5 : shot == "steps" ? 4 : 4.5f); t += dt)
        {
            for (int i = 0; i < people.Count; i++)
            {
                var (figure, pose, start) = people[i];
                bool alive = walking || t < start;
                if (alive)
                {
                    pose.Position += pose.Velocity * dt;
                    for (int k = 0; k < 2; k++) walkers[i].Step(ref pose, pose.Velocity, m, dt / 2);
                    if (shot == "falling" && t + dt >= start) figure.Struck(new Vector3(i % 2 == 0 ? 0.6f : -0.8f, 0, i % 3 == 0 ? -1.5f : 0.5f));
                    people[i] = (figure, pose, start);
                }
                figure.Show(pose, alive, kit, dt);
            }
            await Frame();
        }
    }

    /// <summary>A player's own view through the real rules: drawing, aiming, firing, reloading, running, landing and switching. Film it at 60 frames a second, or at 30 with --half. For a quick look, --every 4 draws one tick in four and --scale 0.4 draws it coarsely.</summary>
    async Task Handling(Camera3D eye, Node3D place, GunView gun, Kit kit, Func<Task> frame)
    {
        const float dt = 1 / 60f;
        bool bare = OS.GetCmdlineUserArgs().Contains("--bare");
        int ticks = 0, every = int.Parse(OS.GetCmdlineUserArgs().SkipWhile(a => a != "--every").Skip(1).FirstOrDefault(OS.GetCmdlineUserArgs().Contains("--half") ? "2" : "1"));
        GetViewport().Scaling3DScale = float.Parse(OS.GetCmdlineUserArgs().SkipWhile(a => a != "--scale").Skip(1).FirstOrDefault("1"));
        var world = BoxWorld.Flat();
        (float Until, Command Does)[] acts =
        [
            (1.3f, new()), (1.9f, new() { Yaw = 0.35f }), (2.4f, new()), (3.3f, new() { Aim = true }), (3.85f, new() { Aim = true, Fire = true }), (4.5f, new() { Aim = true }), (5, new()), (5.45f, new() { Fire = true }), (5.9f, new()),
            (6.5f, new() { Right = 1 }), (7.1f, new() { Right = -1 }), (7.5f, new()), (7.55f, new() { Reload = true }), (10.6f, new()), (12.5f, new() { Forward = 1, Sprint = true }), (12.55f, new() { Forward = 1, Sprint = true, Jump = true }), (13.9f, new() { Forward = 1, Sprint = true }),
            (14.9f, new() { Aim = true }), (15.5f, new()), (18.6f, new() { Reload = true }), (19, new()), (20.6f, new() { Weapon = 2 }), (21.3f, new() { Weapon = 2, Aim = true }), (21.8f, new() { Weapon = 2, Aim = true, Fire = true }), (22.2f, new() { Weapon = 2 }), (24, new() { Weapon = 1 }),
            (25, new()), (26, new() { Grenade = 1 }), (27.3f, new()), (28.2f, new() { Grenade = 2, Aim = true }), (29.4f, new()),
            (30, new()), (31.4f, new() { Stance = Stance.Prone }), (33.6f, new() { Stance = Stance.Prone, Forward = 1 }), (34.6f, new() { Stance = Stance.Prone, Aim = true }), (36, new()), (36.05f, new() { Reload = true }), (36.1f + kit.Weapon.ReloadTimeS, new()),
        ];
        gun.Ground = world;
        bool over = OS.GetCmdlineUserArgs().Contains("--vault");
        bool pistol = OS.GetCmdlineUserArgs().Contains("--sidearm");
        if (pistol) acts = [(1.6f, new() { Weapon = 2 }), (1.8f, new() { Weapon = 2, Reload = true }), (5, new() { Weapon = 2 }), (5.2f, new() { Weapon = 2, Reload = true }), (8, new() { Weapon = 2 })];
        // Crouching, leaning round both sides, hip and aimed, and a jump from standing.
        if (OS.GetCmdlineUserArgs().Contains("--stances")) acts = [(1, new()), (1.9f, new() { Stance = Stance.Crouch }), (2.7f, new()), (3.4f, new() { Lean = 1 }), (4, new()), (4.7f, new() { Lean = -1 }), (5.2f, new()), (5.8f, new() { Aim = true }), (6.5f, new() { Aim = true, Lean = 1 }), (7.2f, new() { Aim = true, Lean = -1 }), (7.8f, new() { Aim = true }), (8.3f, new()), (8.35f, new() { Jump = true }), (9.6f, new())];
        // Setting off, walking, stopping short, backing up, and walking aimed.
        if (OS.GetCmdlineUserArgs().Contains("--walking")) acts = [(1, new()), (2.6f, new() { Forward = 1 }), (3.3f, new()), (4.3f, new() { Forward = -1 }), (4.8f, new()), (5.2f, new() { Aim = true }), (6.6f, new() { Aim = true, Forward = 1 }), (7.2f, new() { Aim = true })];
        // Standing about long enough for the hands to get restless, and a shot fired in the middle of it.
        if (OS.GetCmdlineUserArgs().Contains("--idle")) acts = [(31, new()), (31.2f, new() { Aim = true, Fire = true }), (33, new() { Aim = true })];
        if (OS.GetCmdlineUserArgs().Contains("--steps"))
            foreach (var (from_, to_) in new[] { (new System.Numerics.Vector3(-6, 0, 15.1f), new System.Numerics.Vector3(-2.5f, 0.14f, 15.9f)), (new(-6, 0, 14.2f), new(-2.5f, 0.22f, 15.1f)) })
            {
                world.Add(from_, to_);
                place.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = (to_ - from_).G() }, Position = ((from_ + to_) / 2).G(), MaterialOverride = new StandardMaterial3D { AlbedoColor = new("b5a78c") } });
            }
        // Burst after burst down the sights, as in a long fight.
        bool bursts = OS.GetCmdlineUserArgs().Contains("--bursts");
        if (bursts) acts = [.. Enumerable.Range(0, 24).SelectMany(k => new (float, Command)[] { (0.5f + k, new() { Aim = true }), (1 + k, new() { Aim = true, Fire = true }) })];
        // Crawling on, round a turn, firing on the way, then backward and sideways.
        if (OS.GetCmdlineUserArgs().Contains("--crawling")) acts = [(0.2f, new()), (1.5f, new() { Stance = Stance.Prone }), (5, new() { Stance = Stance.Prone, Forward = 1 }), (6.6f, new() { Stance = Stance.Prone, Forward = 1, Yaw = 0.9f }), (6.8f, new() { Stance = Stance.Prone, Forward = 1, Yaw = 0.9f, Fire = true }), (8.6f, new() { Stance = Stance.Prone, Forward = 1, Yaw = 0.9f }), (9.2f, new() { Stance = Stance.Prone, Yaw = 0.9f }), (12, new() { Stance = Stance.Prone, Yaw = 0.9f, Forward = -1 }), (14.5f, new() { Stance = Stance.Prone, Yaw = 0.9f, Right = 1 })];
        // One thing in the middle of another: changing weapons and running through a reload, then reloading, throwing and crawling with a pistol while lying down.
        if (OS.GetCmdlineUserArgs().Contains("--mixed")) acts = [(1, new()), (1.05f, new() { Reload = true }), (2.1f, new()), (4, new() { Weapon = 2 }), (5.5f, new() { Weapon = 1 }), (5.55f, new() { Reload = true }), (6.8f, new()), (8, new() { Forward = 1, Sprint = true }), (8.5f, new()), (9.8f, new() { Stance = Stance.Prone }), (9.85f, new() { Stance = Stance.Prone, Reload = true }), (13.4f, new() { Stance = Stance.Prone }), (14.4f, new() { Stance = Stance.Prone, Grenade = 1 }), (16, new() { Stance = Stance.Prone }), (17, new() { Stance = Stance.Prone, Weapon = 2 }), (20, new() { Stance = Stance.Prone, Weapon = 2, Forward = 1 })];
        if (over)
        {
            // A low wall ahead, walked up to and gone over.
            var (from_, to_) = (new System.Numerics.Vector3(-5.6f, 0, 13.6f), new System.Numerics.Vector3(-2.8f, 1, 13.85f));
            world.Add(from_, to_);
            place.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = (to_ - from_).G() }, Position = ((from_ + to_) / 2).G(), MaterialOverride = new StandardMaterial3D { AlbedoColor = new("b5a78c") } });
            acts = [(0.8f, new()), (2.9f, new() { Forward = 1 }), (3.6f, new())];
        }
        if (OS.GetCmdlineUserArgs().Contains("--wall"))
        {
            // Crouched up to a tall wall until the gun meets it, along it, up, and away from it.
            var (from_, to_) = (new System.Numerics.Vector3(-7, 0, 14.4f), new System.Numerics.Vector3(-3, 3, 14.7f));
            world.Add(from_, to_);
            place.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = (to_ - from_).G() }, Position = ((from_ + to_) / 2).G(), MaterialOverride = new StandardMaterial3D { AlbedoColor = new("b5a78c") } });
            acts = [(0.6f, new() { Stance = Stance.Crouch }), (2.8f, new() { Stance = Stance.Crouch, Forward = 1 }), (3.4f, new() { Stance = Stance.Crouch, Aim = true }), (4.2f, new() { Right = -1 }), (4.8f, new()), (5.8f, new() { Yaw = 1.5f }), (6.4f, new()), (7.4f, new() { Weapon = 2 })];
        }
        var (state, arms) = (PlayerState.Spawn(bare ? new(200, 0, 225) : new(-4.2f, 0, 17), kit.Movement), Arms.Fresh(kit));
        arms.Primary.Away = 1;
        gun.Settle(state);
        var held = arms.Held;
        float eyeY = float.NaN;
        var walker = new Walker();
        var flying = new List<(Grenade, Node3D)>();
        // A cloud of smoke a little way ahead, to look at over the sights and through a scope.
        Thrown? cloud = null;
        if (OS.GetCmdlineUserArgs().Contains("--smoky"))
        {
            place.AddChild(cloud = new());
            cloud.Burst(kit.Grenades.First(g => g.Stats.Smoke is not null).Stats, state.Position + new System.Numerics.Vector3(-1.5f, 0.2f, -14), 0, 3);
        }
        var (kick, yaw, pitch, shots) = (Vector2.Zero, 0f, 0f, 0);
        float from = float.Parse(OS.GetCmdlineUserArgs().SkipWhile(a => a != "--from").Skip(1).FirstOrDefault("0")), to = float.Parse(OS.GetCmdlineUserArgs().SkipWhile(a => a != "--to").Skip(1).FirstOrDefault("99"));
        for (float t = 0; t < Mathf.Min(to, acts[^1].Until); t += dt)
        {
            var c = acts.First(a => t < a.Until).Does;
            if (OS.GetCmdlineUserArgs().Contains("--pistol")) c.Weapon = 2;
            if (over && c.Forward > 0 && state.Grounded && world.SweepBox(state.Position + new System.Numerics.Vector3(0, 0.5f, 0), 0.3f, 0.1f, Movement.Forward(yaw) * 0.45f).Hit) c.Jump = true;
            yaw = Mathf.Lerp(yaw, c.Yaw, 1 - Mathf.Exp(-dt * 9));
            // The hand on the mouse pulls a climbing gun back down.
            pitch = Mathf.Lerp(pitch, -0.02f, 1 - Mathf.Exp(-dt * 2));
            var now = kick * (1 - Mathf.Exp(-dt * 35));
            (kick, yaw, pitch) = (kick - now, yaw + now.X, pitch + now.Y);
            (c.Yaw, c.Pitch) = (yaw, pitch);
            if (t is > 15.4f and < 15.5f) arms.Primary.Rounds = 0;
            if (pistol && t is > 1.4f and < 1.5f) arms.Primary.Rounds = 0;
            if (pistol && t is > 4.7f and < 4.8f) arms.Primary.Rounds = 5;
            if (bursts) arms.Primary.Rounds = Math.Max(arms.Primary.Rounds, 5);
            if (OS.GetCmdlineUserArgs().Contains("--mixed") && arms.Primary.Reload <= 0) arms.Primary.Rounds = 5;
            // One press for each pistol round.
            if (c.Weapon == 2 && c.Fire) c.Fire = shots++ % 12 < 6;
            Movement.Step(ref state, c, kit.Movement, kit.CarriedKg, world, dt);
            var result = Arms.Step(ref arms, c, state, kit, world, dt);
            kick += new Vector2(result.ViewKick.X, result.ViewKick.Y);
            var inHand = kit.Held(arms.Held);
            if (arms.Held != held) { held = arms.Held; gun.Rebuild(inHand, new("85826a")); }
            if (result.Fired) gun.Fired(inHand);
            (gun.Holding, gun.Throw) = (arms.Ready > 0 ? kit.Grenades[arms.Ready - 1].Stats : null, arms.Throw);
            if (arms.Ready > 0) gun.Toss = c.Aim;
            if (result.Thrown > 0)
            {
                var stats = kit.Grenades[result.Thrown - 1].Stats;
                var shown = Thrown.Model(stats, true);
                place.AddChild(shown);
                flying.Add((new Grenade("", stats, result.ThrowFrom, result.ThrowVelocity), shown));
            }
            foreach (var (grenade, shown) in flying)
            {
                if (!grenade.Burst) grenade.Step(world, dt);
                shown.Position = grenade.Position.G();
                shown.Rotation += new Vector3(7, 2, 0) * (dt * Mathf.Min(1, grenade.Velocity.Length() / 4));
            }
            if (result.Fired && t >= from) Effects.Case(place, gun.Gun, Style.Now!, inHand.Weapon.Look.Shape == Shape.Pistol);
            cloud?.Draw(eye.GlobalPosition, t);
            var at = Movement.Eye(state, kit.Movement, yaw).G();
            // Steps are smoothed out just as they are in play.
            at.Y = eyeY = float.IsNaN(eyeY) ? at.Y : Mathf.Lerp(eyeY, at.Y, 1 - Mathf.Exp(-dt * 30));
            (eye.Position, eye.Rotation) = (at, new(pitch, yaw, -state.Lean * Mathf.DegToRad(kit.Movement.LeanDeg)));
            if (!OS.GetCmdlineUserArgs().Contains("--plain"))
            {
                var pose = Pose.Of(state, arms, yaw, pitch);
                walker.Step(ref pose, state.Wish, kit.Movement, dt);
                gun.Body = walker.Now;
            }
            gun.Show(arms.InHand, state, inHand, new(yaw, pitch), dt);
            eye.Position += new Basis(Vector3.Up, yaw) * gun.Head;
            eye.Basis *= Basis.FromEuler(gun.Nod);
            eye.Fov = Mathf.RadToDeg(2 * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(37)) / float.Lerp(1, inHand.Weapon.Zoom, arms.InHand.Aim))) * (1 + gun.Widen);
            if (t >= from && ticks++ % every == 0) await frame();
        }
    }

    /// <summary>A plain floor in plain light, which is quick to draw and hides nothing.</summary>
    static void Bare(Node3D place)
    {
        var squares = new StandardMaterial3D { AlbedoColor = new("5f5747"), Roughness = 1, Uv1Scale = new(120, 120, 1), AlbedoTexture = new GradientTexture2D { Width = 64, Height = 64, Gradient = new Gradient { Colors = [new("ffffff"), new("ffffff"), new("b0b0b0")], Offsets = [0, 0.93f, 0.95f] }, Fill = GradientTexture2D.FillEnum.Square, FillFrom = new(0.5f, 0.5f), FillTo = new(1, 0.5f) } };
        place.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new(120, 120) }, MaterialOverride = squares, Position = new(200, 0, 200) });
        place.AddChild(new MeshInstance3D { Mesh = new PlaneMesh { Size = new(60, 60) }, MaterialOverride = squares, Position = new(0, 0, 20) });
        var floor = new StaticBody3D();
        floor.AddChild(new CollisionShape3D { Shape = new WorldBoundaryShape3D() });
        place.AddChild(floor);
        place.AddChild(new DirectionalLight3D { RotationDegrees = new(-50, 60, 0), ShadowEnabled = true, LightEnergy = 1.3f });
        place.AddChild(new WorldEnvironment { Environment = new() { BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new("aab4bd"), AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new("c9d4e0"), AmbientLightEnergy = 0.7f } });
    }

    /// <summary>One person going through everything, with the camera keeping up beside them.</summary>
    async Task Follow(Camera3D eye, Node3D place, Kit kit, string shot, Func<Task> frame)
    {
        const float dt = 1 / 30f;
        var world = BoxWorld.Flat();
        if (shot == "followstairs")
            for (int k = 0; k < 9; k++)
            {
                // Eight steps up to a landing, and eight down again further on.
                var (from, to) = k < 8 ? (new System.Numerics.Vector3(198.8f, 0, 198), new System.Numerics.Vector3(201.2f, 0.18f * (k + 1), 207 - 0.3f * k)) : (new System.Numerics.Vector3(198.8f, 0, 198), new System.Numerics.Vector3(201.2f, 1.44f, 204.6f));
                for (int side = 0; side < (k < 8 ? 2 : 1); side++)
                {
                    if (side == 1) (from, to) = (new System.Numerics.Vector3(198.8f, 0, 195.6f + 0.3f * k), new System.Numerics.Vector3(201.2f, 0.18f * (k + 1), 198));
                    world.Add(from, to);
                    var size = (to - from).G();
                    var block = new MeshInstance3D { Mesh = new BoxMesh { Size = size }, Position = ((from + to) / 2).G(), MaterialOverride = new StandardMaterial3D { AlbedoColor = new("8a7f6c") } };
                    place.AddChild(block);
                }
            }

        if (shot == "followdrop")
        {
            // Off a roof as high as somebody can drop from without harm.
            var (from, to) = (new System.Numerics.Vector3(198, 0, 207), new System.Numerics.Vector3(202, 2, 212));
            world.Add(from, to);
            place.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = (to - from).G() }, Position = ((from + to) / 2).G(), MaterialOverride = new StandardMaterial3D { AlbedoColor = new("8a7f6c") } });
        }
        if (shot == "followvault")
            // A low wall to go over, and a crate to climb onto and drop off.
            foreach (var (from, to) in new[] { (new System.Numerics.Vector3(198.8f, 0, 205.8f), new System.Numerics.Vector3(201.2f, 1, 206.05f)), (new System.Numerics.Vector3(198.8f, 0, 199.5f), new System.Numerics.Vector3(201.2f, 0.9f, 201.5f)) })
            {
                world.Add(from, to);
                place.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = (to - from).G() }, Position = ((from + to) / 2).G(), MaterialOverride = new StandardMaterial3D { AlbedoColor = new("8a7f6c") } });
            }

        var m = kit.Movement;
        // Until when, and what they do. Yaw 0 is up the street.
        (float Until, Command Does)[] acts = shot switch
        {
            "follow" => [(0.8f, new()), (2.6f, new() { Forward = 1, Aim = true }), (4.6f, new() { Forward = 1 }), (5.5f, new()), (7.2f, new() { Forward = 1, Sprint = true }), (8.4f, new() { Aim = true }), (10, new() { Forward = -1, Aim = true }), (11, new())],
            "followprofile" => [(0.8f, new()), (3.4f, new() { Forward = 1, Aim = true }), (6, new() { Forward = 1 }), (7, new()), (9, new() { Forward = 1, Sprint = true }), (11, new() { Forward = -1 }), (12, new())],
            "followspot" => [(0.8f, new() { Aim = true }), (2.4f, new() { Aim = true, Yaw = 1.57f }), (4, new() { Aim = true }), (5.6f, new() { Yaw = -1.57f }), (6.4f, new() { Aim = true, Stance = Stance.Crouch, Yaw = -1.57f }), (8, new() { Aim = true, Stance = Stance.Crouch }), (9.6f, new() { Aim = true, Stance = Stance.Crouch, Yaw = 1.57f })],
            "followdiagstops" => [(0.5f, new()), (2.5f, new() { Forward = 1, Right = -1 }), (4, new()), (6.6f, new() { Forward = 1, Right = -1 }), (8, new())],
            "followbackstarts" => [(0.6f, new() { Stance = Stance.Crouch }), (1.8f, new() { Forward = -1, Stance = Stance.Crouch }), (2.8f, new() { Stance = Stance.Crouch }), (3.8f, new()), (5, new() { Forward = 1, Right = -1 }), (6.2f, new() { Aim = true }), (7.6f, new() { Forward = -1, Aim = true }), (8.2f, new() { Aim = true })],
            "followstarts" => [(0.6f, new()), (1.6f, new() { Forward = 1 }), (2.6f, new()), (3.6f, new() { Forward = 1, Aim = true }), (4.6f, new() { Aim = true }), (5.8f, new() { Forward = 1, Sprint = true }), (6.8f, new()), (7.6f, new() { Right = 1, Aim = true }), (8.4f, new() { Right = -1, Aim = true }), (9.2f, new() { Aim = true })],
            "followjump" => [(0.6f, new() { Aim = true }), (0.7f, new() { Jump = true }), (2, new()), (3, new() { Forward = 1 }), (3.1f, new() { Forward = 1, Jump = true }), (4.3f, new() { Forward = 1 }), (5.3f, new() { Forward = 1, Sprint = true }), (5.4f, new() { Forward = 1, Sprint = true, Jump = true }), (6.6f, new() { Forward = 1, Sprint = true }), (7.4f, new()), (7.5f, new() { Jump = true, Right = 1 }), (8.6f, new())],
            "followcrawl" => [(0.2f, new() { Stance = Stance.Prone }), (1.6f, new() { Stance = Stance.Prone }), (4.4f, new() { Stance = Stance.Prone, Forward = 1 }), (4.55f, new() { Stance = Stance.Prone, Forward = 1, Fire = true }), (7.5f, new() { Stance = Stance.Prone, Forward = 1 }), (8.2f, new() { Stance = Stance.Prone, Right = 1 }), (9.2f, new() { Stance = Stance.Prone, Aim = true })],
            "followlieleft" or "followlieright" or "followliefront" or "followlietop" or "followliehandr" or "followliehandl" => [(0.1f, new() { Stance = Stance.Prone }), (2.5f, new() { Stance = Stance.Prone }), (4, new() { Stance = Stance.Prone, Aim = true }), (8, new() { Stance = Stance.Prone, Forward = 1 }), (8.1f, new() { Stance = Stance.Prone, Aim = true, Fire = true }), (8.2f, new() { Stance = Stance.Prone, Reload = true }), (11.6f, new() { Stance = Stance.Prone }), (13.4f, new() { Stance = Stance.Prone, Weapon = 2 }), (14.4f, new() { Stance = Stance.Prone, Weapon = 2, Aim = true })],
            "followwaist1" or "followwaist2" or "followwaistb1" or "followwaistb2" => [(1, new()), (2, new() { Aim = true }), (3, new() { Aim = true, Yaw = 0.9f }), (4, new() { Aim = true, Yaw = -0.5f }), (5.5f, new() { Forward = 1 }), (6.5f, new() { Right = 1, Aim = true }), (7.5f, new() { Forward = 1, Sprint = true }), (9, new() { Stance = Stance.Crouch, Aim = true }), (10, new() { Stance = Stance.Crouch, Forward = 1 }), (12, new() { Stance = Stance.Prone })],
            _ when shot.StartsWith("followliethrow") => [(0.1f, new() { Stance = Stance.Prone }), (1.6f, new() { Stance = Stance.Prone }), (2.6f, new() { Stance = Stance.Prone, Grenade = 1 }), (4.6f, new() { Stance = Stance.Prone })],
            _ when shot.StartsWith("followlieswap") => [(0.1f, new() { Stance = Stance.Prone }), (1.5f, new() { Stance = Stance.Prone }), (3, new() { Stance = Stance.Prone, Weapon = 2 }), (4.2f, new() { Stance = Stance.Prone, Weapon = 1 })],
            "followlieup" => [(0.1f, new() { Stance = Stance.Prone }), (1.5f, new() { Stance = Stance.Prone }), (3, new() { Stance = Stance.Prone, Aim = true, Pitch = 0.6f }), (4.5f, new() { Stance = Stance.Prone, Aim = true, Pitch = 1.3f }), (6, new() { Stance = Stance.Prone, Aim = true, Pitch = -0.2f })],
            "followdown" => [(0.5f, new()), (2.2f, new() { Stance = Stance.Prone }), (3.8f, new()), (4.6f, new() { Stance = Stance.Crouch }), (6, new() { Stance = Stance.Prone }), (7.4f, new() { Stance = Stance.Crouch })],
            "followidle" => [(18, new()), (20, new() { Aim = true })],
            "followstairs" => [(0.6f, new()), (5.2f, new() { Forward = 1 }), (6, new())],
            "followdrop" => [(0.5f, new()), (1.7f, new() { Forward = 1 }), (3.5f, new())],
            "followvault" => [(0.6f, new()), (5.4f, new() { Forward = 1 }), (6.2f, new())],
            "followturn" => [(0.5f, new()), (1.6f, new() { Forward = 1 }), (2.5f, new() { Right = 1 }), (3.4f, new() { Forward = -1 }), (4.3f, new() { Right = -1 }), (5.4f, new() { Forward = 1, Sprint = true }), (6.4f, new() { Forward = 1, Sprint = true, Yaw = 1.6f }), (7, new() { Yaw = 1.6f, Aim = true }), (8, new() { Forward = 1, Yaw = 1.6f, Aim = true }), (9, new() { Yaw = -0.5f, Aim = true }), (10, new() { Forward = 1, Yaw = -0.5f })],
            "followreverse" => [(0.5f, new()), (1.5f, new() { Forward = 1 }), (2.5f, new() { Forward = -1 }), (3.5f, new() { Right = -1 }), (4.5f, new() { Right = 1 }), (5.5f, new() { Forward = 1, Sprint = true }), (6.5f, new() { Stance = Stance.Crouch }), (7.3f, new() { Weapon = 2 }), (8.3f, new() { Weapon = 2, Aim = true })],
            "followlean" => [(0.5f, new() { Aim = true }), (1.5f, new() { Aim = true, Lean = 1 }), (2.5f, new() { Aim = true, Lean = -1 }), (3.5f, new() { Lean = 1, Forward = 1 }), (4.5f, new() { Lean = -1, Right = 1, Aim = true }), (5, new() { Stance = Stance.Crouch }), (6, new() { Stance = Stance.Crouch, Aim = true, Lean = 1 }), (7, new() { Stance = Stance.Crouch, Aim = true, Lean = -1 }), (8, new() { Stance = Stance.Crouch, Lean = 1, Forward = 1 }), (9, new() { Stance = Stance.Prone }), (10, new() { Stance = Stance.Prone, Aim = true, Lean = 1 }), (11, new() { Stance = Stance.Prone, Aim = true, Lean = -1 })],
            "followpistol" => [(0.8f, new() { Weapon = 2 }), (2, new() { Forward = 1 }), (3, new() { Forward = 1, Aim = true }), (4.2f, new() { Forward = 1, Sprint = true }), (5, new() { Right = 1, Aim = true }), (5.8f, new() { Forward = -1 }), (6.6f, new() { Stance = Stance.Crouch, Aim = true }), (7.8f, new() { Stance = Stance.Crouch, Forward = 1 }), (9, new() { Stance = Stance.Prone }), (10, new() { Stance = Stance.Prone, Aim = true }), (11.5f, new() { Stance = Stance.Prone, Forward = 1 })],
            "followlook" => [(0.5f, new() { Aim = true }), (1.5f, new() { Aim = true, Pitch = 0.9f }), (2.5f, new() { Aim = true, Pitch = -0.9f }), (3.5f, new() { Forward = 1, Pitch = 0.7f }), (4.5f, new() { Forward = 1, Pitch = -0.7f }), (5.5f, new() { Stance = Stance.Crouch, Aim = true, Pitch = 0.9f }), (6.5f, new() { Stance = Stance.Crouch, Aim = true, Pitch = -0.7f }), (7.5f, new() { Stance = Stance.Crouch, Forward = 1, Pitch = 0.6f }), (8.5f, new() { Stance = Stance.Prone }), (9.5f, new() { Stance = Stance.Prone, Aim = true, Pitch = 0.5f }), (10.5f, new() { Stance = Stance.Prone, Aim = true, Pitch = -0.25f })],
            "followsteep" => [(0.4f, new() { Aim = true }), (1.6f, new() { Aim = true, Pitch = 1.45f }), (3, new() { Forward = 1, Aim = true, Pitch = 0.7f }), (4, new() { Right = 1, Aim = true, Pitch = 0.7f }), (5.4f, new() { Forward = 1, Aim = true, Pitch = -0.6f }), (6.6f, new() { Aim = true, Pitch = -1.45f }), (7.4f, new() { Weapon = 2 }), (8.2f, new() { Weapon = 2, Aim = true, Pitch = 0.9f }), (9.2f, new() { Weapon = 2, Aim = true, Pitch = -0.9f })],
            "followtoss" => [(0.3f, new()), (1.2f, new() { Grenade = 1 }), (2.6f, new()), (4, new() { Stance = Stance.Prone }), (5, new() { Stance = Stance.Prone, Grenade = 2 }), (6.6f, new() { Stance = Stance.Prone }), (7.6f, new() { Stance = Stance.Prone, Weapon = 2 }), (8.6f, new() { Stance = Stance.Prone, Weapon = 1 })],
            "followunder" => [(0.3f, new()), (1.2f, new() { Grenade = 1, Aim = true }), (1.3f, new() { Aim = true }), (2.8f, new()), (3.8f, new() { Stance = Stance.Crouch }), (4.7f, new() { Stance = Stance.Crouch, Grenade = 2, Aim = true }), (4.8f, new() { Stance = Stance.Crouch, Aim = true }), (6.2f, new() { Stance = Stance.Crouch })],
            "followunderrun" => [(0.8f, new() { Forward = 1 }), (1.6f, new() { Forward = 1, Grenade = 1, Aim = true }), (1.7f, new() { Forward = 1, Aim = true }), (3, new() { Forward = 1 })],
            "followdraw" => [(0.4f, new()), (1.6f, new() { Weapon = 2 }), (2.8f, new() { Weapon = 1 }), (3.4f, new() { Stance = Stance.Crouch }), (4.6f, new() { Stance = Stance.Crouch, Weapon = 2 }), (5.8f, new() { Stance = Stance.Crouch, Weapon = 1 }), (6.4f, new() { Forward = 1 }), (7.6f, new() { Forward = 1, Weapon = 2 }), (8.8f, new() { Forward = 1, Weapon = 1 })],
            "followdrawlow" => [(0.3f, new() { Stance = Stance.Prone }), (1.6f, new() { Stance = Stance.Prone }), (3, new() { Stance = Stance.Prone, Weapon = 2 }), (4.4f, new() { Stance = Stance.Prone, Weapon = 1 }), (5.4f, new() { Forward = 1, Weapon = 2 })],
            "followkneel" => [(0.6f, new() { Aim = true }), (0.95f, new() { Aim = true, Yaw = -1.2f }), (2.2f, new() { Aim = true, Yaw = -1.2f, Stance = Stance.Crouch }), (3.2f, new() { Aim = true, Yaw = -1.2f }), (3.55f, new() { Aim = true }), (4.8f, new() { Aim = true, Stance = Stance.Crouch }), (5.8f, new() { Aim = true }), (6.2f, new() { Aim = true, Yaw = 1.5f }), (7.4f, new() { Aim = true, Yaw = 1.5f, Stance = Stance.Crouch })],
            "followreload" => [(0.2f, new() { Aim = true }), (0.3f, new() { Aim = true, Fire = true }), (3.6f, new() { Reload = true }), (4.4f, new() { Stance = Stance.Crouch, Weapon = 2 }), (4.9f, new() { Stance = Stance.Crouch }), (5, new() { Stance = Stance.Crouch, Aim = true, Fire = true }), (7.4f, new() { Stance = Stance.Crouch, Reload = true }), (8.6f, new() { Stance = Stance.Prone, Weapon = 1 }), (9.2f, new() { Stance = Stance.Prone }), (9.3f, new() { Stance = Stance.Prone, Aim = true, Fire = true }), (12.8f, new() { Stance = Stance.Prone, Reload = true })],
            "followfire" => [(0.5f, new() { Aim = true }), (1.5f, new() { Aim = true, Fire = true }), (2.1f, new() { Aim = true }), (2.3f, new() { Aim = true, Fire = true }), (2.7f, new() { Aim = true }), (2.9f, new() { Aim = true, Fire = true }), (3.5f, new() { Aim = true, Stance = Stance.Crouch }), (4.3f, new() { Aim = true, Fire = true, Stance = Stance.Crouch }), (5, new() { Aim = true, Stance = Stance.Crouch })],
            "followbusy" => [(0.4f, new() { Aim = true }), (0.5f, new() { Aim = true, Fire = true }), (0.6f, new() { Reload = true, Forward = 1 }), (3.6f, new() { Forward = 1 }), (4.4f, new() { Forward = 1, Grenade = 1 }), (5.4f, new() { Forward = 1 }), (6.2f, new() { Stance = Stance.Crouch, Grenade = 2 }), (7.2f, new() { Stance = Stance.Crouch }), (7.3f, new() { Stance = Stance.Crouch, Fire = true, Aim = true }), (7.4f, new() { Stance = Stance.Crouch, Reload = true }), (10.2f, new() { Stance = Stance.Crouch, Forward = 1 }), (11, new() { Stance = Stance.Prone }), (12, new() { Stance = Stance.Prone, Grenade = 2 }), (13, new() { Stance = Stance.Prone })],
            "followflinch" => [(3.2f, new() { Aim = true }), (4.6f, new()), (6.4f, new() { Forward = 1 }), (8, new() { Stance = Stance.Crouch, Aim = true })],
            "followlowidle" => [(8, new() { Stance = Stance.Crouch }), (16, new() { Stance = Stance.Prone })],
            "followhit" => [(6.6f, new() { Aim = true }), (9.5f, new() { Forward = 1 }), (10.5f, new())],
            "followback" => [(0.5f, new()), (3, new() { Forward = -1 }), (5.5f, new() { Forward = -1, Aim = true }), (7.5f, new() { Forward = -1, Right = 1 }), (8.5f, new())],
            "followside" => [(0.6f, new() { Aim = true }), (2.6f, new() { Right = 1, Aim = true }), (4.8f, new() { Right = -1, Aim = true }), (5.8f, new() { Right = 1 }), (6.8f, new() { Right = -1 }), (7.8f, new() { Forward = 1, Right = 1 }), (8.8f, new() { Forward = -1 }), (10, new() { Aim = true })],
            "followlow" => [(0.8f, new() { Aim = true }), (1.8f, new() { Stance = Stance.Crouch, Aim = true }), (4.4f, new() { Forward = 1, Stance = Stance.Crouch }), (6, new() { Right = -1, Stance = Stance.Crouch }), (7.6f, new() { Forward = -1, Stance = Stance.Crouch }), (8.4f, new() { Stance = Stance.Crouch, Aim = true }), (10, new() { Forward = 1 })],
            "followprone" => [(0.6f, new() { Aim = true }), (2.6f, new() { Stance = Stance.Prone, Aim = true }), (5.2f, new() { Stance = Stance.Prone, Forward = 1 }), (6.2f, new() { Stance = Stance.Prone, Right = 1 }), (7.2f, new() { Stance = Stance.Prone, Aim = true }), (8.8f, new() { Stance = Stance.Crouch }), (10, new() { Forward = 1 }), (10.1f, new() { Forward = 1, Jump = true }), (11.3f, new() { Forward = 1 }), (12, new()), (12.1f, new() { Jump = true }), (13.2f, new())],
            "followchange" => [(0.3f, new()), (1.3f, new() { Stance = Stance.Prone, Right = 1 }), (2.2f, new() { Right = 1 }), (3.1f, new() { Forward = 1, Right = 1, Sprint = true }), (4, new() { Stance = Stance.Prone }), (4.6f, new() { Forward = 1, Right = 1, Stance = Stance.Prone }), (5.4f, new() { Right = 1 }), (6.4f, new() { Forward = 1, Sprint = true, Right = -1 }), (6.5f, new() { Forward = 1, Sprint = true, Right = -1, Jump = true }), (6.75f, new() { Forward = 1, Sprint = true, Right = -1 }), (8, new() { Right = 1, Stance = Stance.Crouch }), (9, new() { Grenade = 1, Stance = Stance.Crouch }), (10, new() { Stance = Stance.Crouch })],
            "followhands" => [(0.6f, new()), (1.6f, new() { Aim = true }), (1.8f, new() { Aim = true, Fire = true }), (2, new() { Reload = true }), (5.6f, new()), (5.8f, new() { Weapon = 2 }), (7.4f, new() { Weapon = 2, Aim = true }), (8.6f, new() { Weapon = 1 }), (9.2f, new() { Weapon = 1, Grenade = 1 }), (11.4f, new() { Weapon = 1 })],
            _ => [(1, new() { Aim = true }), (3, new() { Aim = true, Yaw = 1.6f }), (4.5f, new() { Aim = true, Yaw = 3.1f }), (6, new() { Yaw = 1.6f }), (8, new() { Forward = 1, Yaw = 0 }), (10, new() { Forward = 1, Yaw = 1.6f }), (11, new() { Yaw = 1.6f })],
        };
        var figure = new Figure(0, kit, shot == "followside" || shot.StartsWith("followwaist") && shot.EndsWith('2') ? 2 : 0);
        figure.Ground = world;
        place.AddChild(figure);
        var (state, arms, walker, pose) = (PlayerState.Spawn(OS.GetCmdlineUserArgs().Contains("--bare") ? new(200, shot == "followdrop" ? 2 : 0, 210) : new(1.8f, 0, 26), m), Arms.Fresh(kit), new Walker(), default(Pose));
        var at = state.Position.G();
        float yaw = 0, tilt = 0;
        // With --glb FILE, the library's own figure goes along behind, playing its own clips untouched: what the movement should look like.
        Node3D? twin = null;
        AnimationPlayer? plays = null;
        if (OS.GetCmdlineUserArgs().SkipWhile(a => a != "--glb").Skip(1).FirstOrDefault() is { } glb)
        {
            var (doc, read) = (new GltfDocument(), new GltfState());
            doc.AppendFromFile(glb, read);
            place.AddChild(twin = (Node3D)doc.GenerateScene(read));
            plays = (AnimationPlayer)twin.FindChild("AnimationPlayer", true, false);
            foreach (var name in plays.GetAnimationList()) if (name.Contains("Loop")) plays.GetAnimation(name).LoopMode = Animation.LoopModeEnum.Linear;
        }
        var thrown = new Thrown { HandOf = _ => figure.Holding };
        place.AddChild(thrown);
        for (float t = 0; t < acts[^1].Until; t += dt)
        {
            var c = acts.First(a => t < a.Until).Does;
            yaw = Mathf.RotateToward(yaw, c.Yaw, 3.2f * dt);
            c.Yaw = yaw;
            c.Pitch = tilt = Mathf.MoveToward(tilt, c.Pitch, 2.4f * dt);
            if (shot == "followvault" && c.Forward > 0 && state.Grounded && world.SweepBox(state.Position + new System.Numerics.Vector3(0, 0.5f, 0), 0.3f, 0.1f, Movement.Forward(yaw) * 0.45f).Hit) c.Jump = true;
            for (int k = 0; k < 2; k++)
            {
                Movement.Step(ref state, c, m, 12, world, dt / 2);
                var did = Arms.Step(ref arms, c, state, kit, world, dt / 2);
                if (did.Fired) figure.Fired(kit);
                if (did.Thrown > 0) thrown.Show(new(0, (byte)did.Thrown, kit.Grenades[did.Thrown - 1].Id, did.ThrowFrom, did.ThrowVelocity), kit.Grenades[did.Thrown - 1].Stats);
                thrown.Fly(world, dt / 2);
                pose = Pose.Of(state, arms, c.Yaw, c.Pitch);
                walker.Step(ref pose, state.Wish, m, dt / 2);
                // Shown every tick, as it is in the game: what only lasts one would be missed.
                if (k == 0) figure.Show(pose, true, kit, dt / 2);
            }
            if (shot == "followflinch")
                foreach (var (when, near) in new[] { (0.8f, 1f), (1.9f, 0.4f), (2.0f, 0.8f), (2.1f, 0.6f), (2.2f, 1f), (2.35f, 0.7f), (3.8f, 1f), (5.4f, 1f), (7.2f, 1f) })
                    if (t <= when && t + dt > when) figure.Passed(new Vector3(1, 0, 0.3f), near);
            if (shot == "followhit")
                foreach (var (when, zone) in new[] { (1f, Zone.Chest), (2.2f, Zone.Stomach), (3.4f, Zone.Shoulders), (4.6f, Zone.Legs), (5.8f, Zone.Head), (8, Zone.Chest), (8.8f, Zone.Legs) })
                    if (t <= when && t + dt > when) figure.Struck(new Vector3(0.2f, 0, 1.3f), zone);
            figure.Show(pose, true, kit, dt / 2);
            if (twin is not null && plays is not null)
            {
                twin.Transform = new(new Basis(Vector3.Up, yaw + Mathf.Pi), state.Position.G() + new Basis(Vector3.Up, yaw) * (shot == "followprofile" ? new Vector3(0, 0, 1.7f) : new Vector3(-1.5f, 0, 0.3f)));
                float pace = state.Velocity.Length();
                string clip = state.Height < 1.4f ? pace > 0.4f ? "Crouch_Fwd_Loop" : "Crouch_Idle_Loop" : pace > 5.2f ? "Sprint_Loop" : pace > 2.8f ? "Jog_Fwd_Loop" : pace > 0.4f ? "Walk_Loop" : "Idle_Loop";
                if (plays.CurrentAnimation != clip) plays.Play(clip, 0.2);
            }
            at = (at + state.Velocity.G() * dt * 0.9f).Lerp(state.Position.G(), 1 - Mathf.Exp(-dt * 7));
            (eye.Position, eye.Fov) = (at + (shot == "followprofile" ? twin is null ? new Vector3(3.2f, 1, 0) : new Vector3(4.7f, 1, 0.85f) : (shot is "followstairs" or "followvault" ? new Vector3(3.4f, 1.1f, 0) : new Vector3(shot == "followside" ? 0.6f : 2.6f, 1.25f, shot == "followside" ? -2.9f : -1.3f))), 50);
            if (shot.StartsWith("followwaist"))
            {
                // Where jacket meets trousers, from the front or the back.
                float mid = Mathf.Max(0.25f, state.Height * 0.56f);
                eye.Position = at + new Vector3(0.75f, mid + 0.25f, shot.Contains('b') ? 1.05f : -1.05f);
                eye.LookAt(at + new Vector3(0, mid, state.Height < 0.8f ? 0.5f : 0));
                await frame();
                continue;
            }
            if (shot.StartsWith("followlie"))
            {
                // Lying down, close up from one side.
                eye.Position = at + shot["followlie".Length..].Replace("throw", "").Replace("swap", "") switch { "left" or "up" => new Vector3(-1.9f, 0.75f, -0.5f), "right" => new(1.9f, 0.75f, -0.5f), "front" => new(0.35f, 0.65f, -2.3f), "handr" => new(0.75f, 0.55f, -0.95f), "handl" => new(-0.75f, 0.55f, -0.95f), _ => new(0.02f, 2.7f, 0.25f) };
                // A throw takes the legs as well.
                if (shot.Contains("throw") && !shot.EndsWith("front")) eye.Position += new Vector3(0.45f * Mathf.Sign(eye.Position.X - at.X), 0.25f, 0);
                eye.LookAt(at + new Vector3(0, 0.2f, shot.EndsWith("front") || shot.StartsWith("followliehand") ? -0.2f : 0.25f));
                await frame();
                continue;
            }
            // With --front or --behind, along the way they face.
            if (OS.GetCmdlineUserArgs().Contains("--front")) eye.Position = at + new Vector3(0.5f, 1.25f, -2.9f);
            if (OS.GetCmdlineUserArgs().Contains("--behind")) eye.Position = at + new Vector3(0.7f, 1.4f, 2.9f);
            // With --left, from the other side.
            if (OS.GetCmdlineUserArgs().Contains("--left")) eye.Position += new Vector3(2 * (at.X - eye.Position.X), 0, 0);
            eye.LookAt(at + new Vector3(0, shot is "followprone" or "followdrawlow" or "followcrawl" or "followdown" ? 0.6f : 0.88f, shot == "followprofile" && twin is not null ? 0.85f : 0));
            await frame();
        }
    }

    /// <summary>One person after another going down: standing, aiming, on the move, crouched, from different hits. "falls2" and "falls3" show others.</summary>
    async Task Falls(Camera3D eye, Node3D place, Kit kit, string shot, Func<Task> frame)
    {
        const float dt = 1 / 30f;
        var world = BoxWorld.Flat();
        var m = kit.Movement;
        // What they were doing, which way the round shoves them (their right, up, their back), and where it hit.
        (Command Does, Vector3 Push, Zone Zone)[] all =
        [
            (new() { Aim = true }, new(0.2f, 0, 1.3f), Zone.Chest), (new() { Forward = 1 }, new(0, 0, 1.3f), Zone.Chest), (new() { Forward = 1, Sprint = true }, new(0.5f, 0, 1.2f), Zone.Stomach),
            (new() { Aim = true }, new(0, 0, 1.9f), Zone.Head), (new() { Right = 1, Aim = true }, new(-1.2f, 0, 0.4f), Zone.Chest), (new() { Stance = Stance.Crouch, Aim = true }, new(0.3f, 0, 1.3f), Zone.Chest),
            (new() { Forward = 1, Sprint = true }, new(0, 0, -1.3f), Zone.Legs), (new(), new(0, 0, -1.3f), Zone.Chest), (new() { Forward = -1, Aim = true }, new(1, 2.4f, 1.6f), Zone.Chest),
            // Against a wall behind, running at one, and over a crate.
            (new() { Aim = true }, new(0.3f, 0, 1.3f), Zone.Chest), (new() { Forward = 1 }, new(0, 0, -0.6f), Zone.Stomach), (new() { Aim = true }, new(0, 0, 1.3f), Zone.Stomach),
        ];
        int first = (shot[^1] is >= '1' and <= '9' ? shot[^1] - '1' : 0) * 3;
        for (int i = first; i < first + 3; i++)
        {
            var (does, push, zone) = all[i % all.Length];
            var figure = new Figure(i, kit, i % 2 == 1 ? 2 : 0);
            place.AddChild(figure);
            StaticBody3D? block = null;
            if (i >= 9)
            {
                var size = i == 11 ? new Vector3(1.4f, 0.5f, 0.6f) : new Vector3(3, 2.4f, 0.2f);
                place.AddChild(block = new StaticBody3D { Position = new(200, size.Y / 2, i switch { 9 => 210.55f, 10 => 206.9f, _ => 210.75f }) });
                block.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = size } });
                block.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = size }, MaterialOverride = new StandardMaterial3D { AlbedoColor = new("8a7f6c") } });
            }
            var (state, arms, walker, pose) = (PlayerState.Spawn(new(200, 0, 210), m), Arms.Fresh(kit), new Walker(), default(Pose));
            var at = state.Position.G();
            for (float t = 0; t < 4; t += dt)
            {
                bool alive = t < 1.2f;
                for (int k = 0; k < 2 && alive; k++)
                {
                    Movement.Step(ref state, does, m, 12, world, dt / 2);
                    Arms.Step(ref arms, does, state, kit, world, dt / 2);
                    pose = Pose.Of(state, arms, 0, 0);
                    walker.Step(ref pose, state.Wish, m, dt / 2);
                }
                if (alive && t + dt >= 1.2f) figure.Struck(push, zone);
                figure.Show(pose, alive, kit, dt);
                at = at.Lerp(figure.Middle with { Y = 0 }, 1 - Mathf.Exp(-dt * 8));
                (eye.Position, eye.Fov) = (at + new Vector3(2.7f, 1.35f, -1.7f), 52);
                eye.LookAt(at + new Vector3(0, 0.7f, 0));
                await frame();
            }
            figure.QueueFree();
            block?.QueueFree();
        }
    }

    /// <summary>People following commands through the real rules, close up.</summary>
    async Task Act(Camera3D eye, Node3D place, Kit kit, string shot, Func<Task> frame)
    {
        const float right = -Mathf.Pi / 2, dt = 1 / 30f;
        var world = BoxWorld.Flat();
        (eye.Position, eye.Fov) = (new(-1.2f, 1.45f, 31), 44);
        eye.LookAt(new(-1.2f, 0.9f, 26));
        // Who, where, which way, and what they do at each moment.
        (Vector3 At, float Yaw, bool Foe, Func<float, Command> Does, float[] Hits)[] cast = shot == "throwing"
            ? [
                (new(-3.2f, 0, 26.6f), right - 0.35f, false, t => new() { Grenade = t is > 0.4f and < 1.3f ? 1 : 0, Aim = t > 3 }, []),
                (new(-1.4f, 0, 26.9f), Mathf.Pi + 0.35f, false, t => new() { Weapon = t is > 0.4f and < 2.6f ? 2 : 1, Aim = t is > 1.7f and < 2.5f or > 4 }, []),
                (new(0.4f, 0, 26.6f), Mathf.Pi, true, t => new() { Aim = true }, [0.6f, 1.6f, 2.6f, 2.8f]),
                (new(2.4f, 0, 25.4f), -right, true, t => new() { Grenade = t is > 1.6f and < 2 ? 1 : 0, Forward = t is > 1 and < 3.2f ? 1 : 0 }, []),
            ]
            : [
                (new(-7.4f, 0, 27.2f), right, false, t => new() { Forward = t < 1.3f || t > 3.2f ? 1 : 0, Stance = t is > 1.9f and < 4.6f ? Stance.Prone : Stance.Stand, Aim = t is > 2 and < 3 }, []),
                (new(0.7f, 0, 26.9f), Mathf.Pi + 0.2f, true, t => new() { Aim = true, Lean = t is > 0.5f and < 1.6f ? 1 : t is > 1.9f and < 3 ? -1 : 0, Stance = t > 3.5f ? Stance.Crouch : Stance.Stand }, []),
                (new(1.6f, 0, 25.3f), -right, true, t => new() { Forward = t is > 0.4f and < 1.1f or > 3 ? 1 : 0, Right = t is > 1.7f and < 2.4f ? 1 : 0, Jump = t is > 4 and < 4.1f }, []),
            ];
        var who = new (Figure Figure, PlayerState State, Arms Arms, Walker Walker, Pose Pose)[cast.Length];
        for (int i = 0; i < cast.Length; i++)
        {
            place.AddChild(who[i].Figure = new Figure(i, kit, cast[i].Foe ? 2 : 0));
            (who[i].State, who[i].Arms, who[i].Walker) = (PlayerState.Spawn(cast[i].At.N(), kit.Movement), Arms.Fresh(kit), new());
        }
        for (float t = 0; t < 5.5f; t += dt)
        {
            for (int i = 0; i < cast.Length; i++)
            {
                var c = cast[i].Does(t) with { Yaw = cast[i].Yaw };
                for (int k = 0; k < 2; k++)
                {
                    Movement.Step(ref who[i].State, c, kit.Movement, 12, world, dt / 2);
                    Arms.Step(ref who[i].Arms, c, who[i].State, kit, world, dt / 2);
                    who[i].Pose = Pose.Of(who[i].State, who[i].Arms, c.Yaw, 0);
                    who[i].Walker.Step(ref who[i].Pose, who[i].State.Wish, kit.Movement, dt / 2);
                }
                foreach (var hit in cast[i].Hits) if (t <= hit && t + dt > hit) who[i].Figure.Struck(new Vector3(Mathf.Sin(hit * 5), 0, -1).Normalized() * 1.3f);
                who[i].Figure.Show(who[i].Pose, true, kit, dt);
            }
            await frame();
        }
    }

    /// <summary>The weapon and arms on screen, at moments worth checking.</summary>
    async Task Hands(Camera3D eye, GunView gun, Kit kit, Rules rules, string folder, string only)
    {
        game.ShowPlace(rules.Map);
        if (OS.GetCmdlineUserArgs().Contains("--sidearm")) { kit = kit.Held(1); gun.Rebuild(kit, new("85826a")); }
        (eye.Position, eye.Fov) = (new(-4.2f, 1.6f, 14), 74);
        eye.LookAt(new(-4.2f, 1.4f, 2));
        var state = PlayerState.Spawn(default, kit.Movement);
        state.Grounded = true;
        Transform3D? level = null;
        async Task Take(string name, float aim = 0, float lowered = 0, float reload = 0, float away = 0, float blocked = 0, float pace = 0, float stride = 0, float fired = 0, bool empty = false, float lean = 0, float thrown = 0, bool toss = false, bool rising = false, float vault = 0)
        {
            if (only != "" && !only.Split(',').Any(name.Contains)) return;
            if (level is { } was) gun.GetParent<Node3D>().GlobalTransform = was;
            var arms = Arms.Fresh(kit);
            var g = arms.Primary;
            (g.Aim, g.Lowered, g.Away, g.Blocked) = (aim, lowered, away, blocked);
            if (empty) g.Rounds = 0;
            var p = state;
            (p.Velocity, p.Stride, p.Lean) = (new System.Numerics.Vector3(0, 0, -pace), stride, lean);
            gun.Settle(p);
            gun.Throw = 0;
            if (rising) gun.Show(g with { Away = 1 }, p, kit, default, 0.05f);
            for (int i = 0; i < 60; i++) gun.Show(g, p, kit, default, 0.05f);
            for (float r = 0.01f; r <= vault; r += 0.01f)
            {
                // The wall's top passes under the eye as the body goes over.
                var head = gun.GetParent<Node3D>();
                level ??= head.GlobalTransform;
                var top = level.Value * new Vector3(0, -0.6f + 0.18f * Mathf.Sin(r * Mathf.Pi), -0.5f + r);
                (p.Vault, p.VaultAt, g.Lowered) = (r, new(top.X, top.Y, top.Z), Mathf.Min(1, r * 5));
                gun.Show(g, p, kit, default, 0.008f);
                head.GlobalTransform = level.Value * new Transform3D(Basis.FromEuler(gun.Nod), Vector3.Zero);
            }
            (gun.Holding, gun.Toss) = (thrown is > 0 and <= 0.5f ? kit.Grenades[0].Stats : null, toss);
            for (float r = 0.01f; r <= thrown; r += 0.01f) { gun.Throw = r; if (r > 0.5f) gun.Holding = null; gun.Show(g, p, kit, default, 0.012f); }
            for (float r = 0.01f; r < reload; r += 0.01f) gun.Show(g with { Reload = r }, p, kit, default, 0.025f);
            g.Reload = reload;
            if (fired > 0) { gun.Fired(kit); for (float t = 0; t < fired; t += 0.01f) gun.Show(g, p, kit, default, 0.01f); }
            else gun.Show(g, p, kit, default, 0.016f);
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/hands_{name}.png");
        }
        await Take("00hip");
        await Take("01walk", pace: 2.5f, stride: 1.5f);
        await Take("02sprint", lowered: 1, pace: 5.6f, stride: 1.5f);
        await Take("02sprintb", lowered: 1, pace: 5.6f, stride: 4.6f);
        await Take("03aim", aim: 1);
        await Take("04raising", aim: 0.5f);
        await Take("05fired", fired: 0.03f);
        await Take("06firedaim", aim: 1, fired: 0.03f);
        await Take("07away", away: 0.5f);
        await Take("08blocked", blocked: 1);
        foreach (float at in new[] { 0.1f, 0.18f, 0.25f, 0.3f, 0.36f, 0.42f, 0.5f, 0.55f, 0.58f, 0.63f, 0.7f, 0.8f, 0.9f }) await Take($"3throw{at:0.00}", away: 1, thrown: at);
        foreach (float at in new[] { 0.42f, 0.5f, 0.58f, 0.66f, 0.8f }) await Take($"4toss{at:0.00}", away: 1, thrown: at, toss: true);
        foreach (float at in new[] { 0.9f, 0.7f, 0.5f, 0.3f, 0.15f }) await Take($"5draw{at:0.00}", away: at, rising: true);
        foreach (float at in new[] { 0.08f, 0.16f, 0.25f, 0.35f, 0.5f, 0.65f, 0.75f, 0.85f, 0.95f }) await Take($"6vault{at:0.00}", vault: at);
        foreach (float at in new[] { 0.05f, 0.11f, 0.14f, 0.17f, 0.22f, 0.27f, 0.35f, 0.43f, 0.5f, 0.56f, 0.6f, 0.65f, 0.69f, 0.73f, 0.77f, 0.8f, 0.9f }) await Take($"1reload{at:0.00}", reload: at);
        foreach (float at in new[] { 0.05f, 0.1f, 0.17f, 0.22f, 0.3f, 0.4f, 0.47f, 0.53f, 0.58f, 0.64f, 0.7f, 0.77f, 0.815f, 0.84f, 0.87f, 0.91f, 0.95f }) await Take($"2empty{at:0.00}", reload: at, empty: true);
    }

    /// <summary>Every long weapon and the pistol side by side, from both sides and from the front.</summary>
    async Task Guns(Camera3D eye, Node3D place, Rules rules, string folder)
    {
        Bare(place);
        string[] kits = ["loadout.rifleman", "loadout.quiet", "my:weapon.brack_rifle,ammo.heavy_rifle_ball;weapon.wren_pistol,ammo.pistol_ball;armor.plate;", "loadout.marksman", "loadout.pointman", "loadout.raider", "loadout.gunner"];
        var middle = new Vector3(200, 30, 200);
        var all = kits.Select(k => rules.KitOrFirst(k)).Append(rules.KitOrFirst(kits[0]).Sidearm!).ToArray();
        for (int i = 0; i < all.Length; i++)
        {
            var model = new GunModel(all[i]);
            place.AddChild(model);
            // Lying along X, two to a row.
            model.Transform = new(new Basis(Vector3.Up, Mathf.Pi / 2), middle + new Vector3(i % 2 * 1.05f - 0.52f, 0.52f - i / 2 * 0.33f, 0));
        }
        eye.Fov = 30;
        eye.AddChild(new DirectionalLight3D { RotationDegrees = new(-35, 30, 0), LightEnergy = 1.2f });
        foreach (var (name, from) in new[] { ("left", new Vector3(-0.3f, 0.35f, 3)), ("right", new Vector3(0.3f, 0.35f, -3)), ("front", new Vector3(-2.2f, 0.5f, 1.8f)) })
        {
            eye.Position = middle + from;
            eye.LookAt(middle + new Vector3(0, 0, 0));
            for (int i = 0; i < 3; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/guns_{name}.png");
        }
    }

    async Task Run()
    {
        var args = OS.GetCmdlineUserArgs();
        string Value(string key, string other) => Array.IndexOf(args, key) is >= 0 and var i ? args[i + 1] : other;
        string look = Style.Now?.Name ?? "now", folder = Value("--out", "/tmp"), only = Value("--only", "");
        var rules = Rules.Build(ConfigStore.Load(Main.ConfigFolder), "match.market");
        var kit = rules.KitOrFirst(Value("--kit", "loadout.rifleman"));
        if (args.Contains("--sidearm")) kit = kit.Sidearm!;
        game.SetProcess(false);
        foreach (var child in game.GetChildren()) if (child is CanvasLayer layer) layer.Visible = false; else if (child is CanvasItem item) item.Visible = false;
        var place = new Node3D();
        string shown = "";
        AddChild(place);
        var eye = new Camera3D { Near = 0.02f, Far = 300 };
        AddChild(eye);
        eye.Current = true;
        var gun = new GunView();
        eye.AddChild(gun);
        gun.Rebuild(kit, Figure.Cloth(1));
        if (Array.IndexOf(args, "--flight") is >= 0 and var flight) { await Flight(eye, place, kit, rules, int.Parse(args[flight + 1])); return; }
        if (args.Contains("--tour")) { await Tour(eye, place, kit, rules); return; }
        if (Array.IndexOf(args, "--moves") is >= 0 and var shot) { await Moves(eye, place, gun, kit, rules, args[shot + 1]); return; }
        if (args.Contains("--guns")) { gun.Visible = false; await Guns(eye, place, rules, folder); return; }
        if (args.Contains("--hands")) { await Hands(eye, gun, kit, rules, folder, only); return; }
        foreach (var scene in Scenes)
        {
            if (only == "" && scene.Name is "crowd" or "walk" or "sprint" or "jog" or "strafe" or "sneak" or "turning" or "retreat" or "falling" or "fallen" or "reloading" or "prone") continue;
            if (only != "" && !only.Split(',').Contains(scene.Name)) continue;
            var map = scene.Name == "depot" ? "match.depot" : scene.Name.StartsWith("harbor") ? "match.harbor_skirmish" : scene.Name.StartsWith("district") ? "match.district" : "match.market";
            if (map != shown) { game.ShowPlace(Rules.Build(rules.Store, shown = map).Map); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
            foreach (var old in place.GetChildren()) old.QueueFree();
            int id = 1;
            foreach (var p in scene.People)
            {
                var m = kit.Movement;
                var figure = new Figure(id++, kit, p.Foe ? 2 : 0, "", rules.Store is { } store && Rules.Build(store, map).Match.Skirmish is { } two ? two.Sides[p.Foe ? 1 : 0].Color : null);
                place.AddChild(figure);
                var still = new Pose
                {
                    Position = p.At.N(), Yaw = p.Facing, Height = p.Stance switch { Stance.Crouch => m.CrouchHeight, Stance.Prone => m.ProneHeight, _ => m.StandHeight }, Aim = p.Aim, Lowered = p.Lowered, Reload = p.Reload, Stride = p.Stride, Grounded = true,
                    Velocity = (new Vector3(-Mathf.Sin(p.Facing + p.Slant), 0, -Mathf.Cos(p.Facing + p.Slant)) * p.Pace).N(),
                };
                still.Steps = Steps.Steady(still);
                figure.Show(still, true, kit, 0.016f);
                if (p.Dead > 0) figure.Struck(new Vector3(p.Pace > 0 ? 1.2f : -1.8f, 0, 0.2f));
                for (float dead = 0; dead < p.Dead; dead += 1 / 60f) { figure.Show(default, false, kit, 1 / 60f); await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame); }
            }
            eye.Position = scene.Eye;
            eye.LookAt(scene.Target);
            eye.Fov = scene.Fov;
            gun.Visible = scene.Gun;
            var state = PlayerState.Spawn(default, kit.Movement);
            state.Grounded = true;
            var arms = Arms.Fresh(kit);
            arms.Primary.Aim = scene.Aim;
            for (int i = 0; i < 40; i++) gun.Show(arms.Primary, state, kit, default, 0.05f);
            if (scene.Name == "fight" && Style.Now is { } style)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                Effects.Blast(place, new(4.4f, 0.1f, 2.2f), style);
                for (int i = 0; i < 7; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                foreach (var hit in new Vector3[] { new(0.4f, 0.8f, 12.5f), new(1.3f, 1.0f, 12.5f), new(2.1f, 0.55f, 12.5f) }) Effects.Impact(place, hit, Vector3.Back, "material.wood", style);
                gun.Fired(kit);
                Effects.Case(place, gun.Gun, style);
                gun.Show(arms.Primary, state, kit, default, 0.012f);
            }
            for (int i = 0; i < (scene.Name == "fight" ? 3 : 6); i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            GetViewport().GetTexture().GetImage().SavePng($"{folder}/{scene.Name}_{look}.png");
            GD.Print($"GALLERY {scene.Name} {look} draws {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame)} triangles {RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame)}");
        }
    }
}
