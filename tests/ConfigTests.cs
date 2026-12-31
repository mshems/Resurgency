using Resurgency.Sim;
using Xunit;

public static class Shipped
{
    public static string Folder { get; } = Find();
    static string Find()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "game", "config"))) return Path.Combine(d.FullName, "game", "config");
        throw new DirectoryNotFoundException("game/config");
    }
    public static Kit Kit(string loadout = "loadout.rifleman") => ConfigStore.Load(Folder).BuildKit(loadout);
}

public class ConfigTests
{
    static ConfigStore With(string id, string body)
    {
        var store = ConfigStore.Load(Shipped.Folder);
        store.Add("test.json", $"{{\n\"id\": \"{id}\",\n{body}\n}}");
        return store;
    }

    static string Loadout(string weapon = "weapon.harrow_carbine", string attachments = "") =>
        $"\"name\": \"T\", \"armor\": \"armor.plate\", \"movement\": \"movement.infantry\", \"gear_weight_kg\": 3.8, \"primary\": {{ \"weapon\": \"{weapon}\", \"ammo\": \"ammo.light_rifle_ball\", \"attachments\": [{attachments}] }}";

    [Fact]
    public void LaterFilesWinAndNestedValuesMerge()
    {
        var w = Shipped.Kit().Weapon;
        Assert.Equal(368, w.BarrelMm);          // from the mixin
        Assert.Equal(0.24f, w.AimTimeS);        // the mixin beats the base
        Assert.Equal(700, w.RoundsPerMinute);   // from the base
        Assert.Equal(0.85f, w.Recoil.PitchDeg); // nested, from the mixin
        Assert.Equal(0.45f, w.Recoil.ReturnFraction);
    }

    [Fact]
    public void AttachmentsChangeHandlingAndWeight()
    {
        var plain = Shipped.Kit();
        var store = With("loadout.t", Loadout(attachments: "\"attachment.suppressor_light\", \"attachment.foregrip\""));
        var kit = store.BuildKit("loadout.t", out var origins);
        Assert.Equal(0.24f * 1.12f, kit.Weapon.AimTimeS, 4);
        Assert.Equal(0.85f * 0.92f * 0.8f, kit.Weapon.Recoil.PitchDeg, 4);
        Assert.Equal(plain.CarriedKg + 0.65f, kit.CarriedKg, 3);
        Assert.Equal(3, origins["aim_time_s"].Count);
        Assert.StartsWith("base/rifle.json:", origins["aim_time_s"][0]);
    }

    [Fact]
    public void ANewWeaponNeedsOnlyAFile()
    {
        var store = With("weapon.long", "\"extends\": [\"weapon.harrow_carbine\"], \"name\": \"Long\", \"barrel_mm\": 508");
        store.Add("l.json", "{\"id\": \"loadout.t\", " + Loadout("weapon.long") + "}");
        var kit = store.BuildKit("loadout.t");
        Assert.Equal(880, kit.Ammo.MuzzleSpeed(kit.Weapon.BarrelMm), 2);
        Assert.Equal(796, kit.Ammo.MuzzleSpeed(368), 2);
    }

    [Theory]
    [InlineData("\"extends\": [\"weapon.harrow_carbine\"], \"aim_tme_s\": 1", "test.json:3", "aim_tme_s")]
    [InlineData("\"extends\": [\"weapon.missing\"]", "test.json:3", "weapon.missing")]
    [InlineData("\"extends\": [\"weapon.t\"]", "test.json:3", "circle")]
    [InlineData("\"extends\": [\"weapon.harrow_carbine\"], \"weight_kg\": \"heavy\"", "test.json:3", "weight_kg")]
    public void MistakesNameTheFileAndLine(string body, string where, string what)
    {
        var store = With("weapon.t", body);
        store.Add("l.json", "{\"id\": \"loadout.t\", " + Loadout("weapon.t") + "}");
        var e = Assert.Throws<ConfigException>(() => store.BuildKit("loadout.t"));
        Assert.Contains(where, e.Message);
        Assert.Contains(what, e.Message);
    }

    [Fact]
    public void AnAttachmentNeedsAFreeSlot()
    {
        var store = With("loadout.t", Loadout(attachments: "\"attachment.foregrip\", \"attachment.foregrip\""));
        Assert.Contains("slot", Assert.Throws<ConfigException>(() => store.BuildKit("loadout.t")).Message);
    }

    [Fact]
    public void ASidearmHasItsOwnStatsAndSharesTheWeight()
    {
        var kit = Shipped.Kit();
        var second = kit.Held(1);
        Assert.Equal("weapon.wren_pistol", second.WeaponId);
        Assert.Equal(370, second.MuzzleSpeed, 1);
        Assert.Equal(kit.CarriedKg, second.CarriedKg);
        Assert.Equal(17.1f, kit.CarriedKg, 3);
        Assert.Same(kit, kit.Held(0));
    }

    [Fact]
    public void WeaponsGoInTheRightPlace()
    {
        var store = With("loadout.t", Loadout("weapon.wren_pistol"));
        Assert.Contains("is a sidearm", Assert.Throws<ConfigException>(() => store.BuildKit("loadout.t")).Message);
    }

    [Fact]
    public void ASelfMadeKitSurvivesTheTripAsText()
    {
        var rules = Rules.Build(ConfigStore.Load(Shipped.Folder));
        var pick = new Pick(new() { Weapon = "weapon.harrow_rifle", Ammo = "ammo.light_rifle_ap", Attachments = ["attachment.scope_3x", "attachment.extended_magazine_light"] }, null, "armor.soft");
        Assert.True(Pick.TryParse(pick.ToString(), out var back));
        Assert.Equal(pick.ToString(), back.ToString());
        var kit = rules.KitOrFirst(pick.ToString());
        Assert.Equal(pick.ToString(), kit.Id);
        Assert.Equal((3f, 45f, 210f), (kit.Weapon.Zoom, kit.Weapon.MagazineRounds, kit.Weapon.Look.MagazineMm));
        Assert.Null(kit.Sidearm);
        Assert.Equal(1.5f + 3 + 4 + 0.5f + 0.35f + 6 * 0.7f, kit.CarriedKg, 3);
    }

    [Theory]
    [InlineData("my:weapon.harrow_rifle,ammo.pistol_ball;;armor.soft")]
    [InlineData("my:weapon.nothing,ammo.pistol_ball;;armor.soft")]
    [InlineData("my:weapon.harrow_rifle,ammo.light_rifle_ball,attachment.scope_3x,attachment.dot_sight;;armor.soft")]
    [InlineData("my:weapon.harrow_rifle,ammo.light_rifle_ball;weapon.harrow_rifle,ammo.light_rifle_ball;armor.soft")]
    [InlineData("my:;;")]
    [InlineData("junk")]
    public void AKitThatCannotExistBecomesTheStandardOne(string text) =>
        Assert.Equal("loadout.rifleman", Rules.Build(ConfigStore.Load(Shipped.Folder)).KitOrFirst(text).Id);

    /// <summary>Every weapon with every part and load the screen can offer has to build.</summary>
    [Fact]
    public void EverythingOnOfferWorks()
    {
        var rules = Rules.Build(ConfigStore.Load(Shipped.Folder));
        var c = rules.Catalog;
        int tried = 0;
        foreach (var id in c.WeaponIds(false).Concat(c.WeaponIds(true)))
            foreach (var ammo in c.AmmoFor(id))
            {
                var part = c.Weapons[id].Slots.Keys.Select(s => c.Fitting(id, s).LastOrDefault()).OfType<string>().ToArray();
                var gun = new GunChoice { Weapon = id, Ammo = ammo, Attachments = part };
                var usual = rules.Store.Build<LoadoutStats>("loadout.rifleman");
                var pick = c.Weapons[id].Sidearm ? new Pick(usual.Primary, gun, "armor.none") : new Pick(gun, null, "armor.none");
                Assert.Equal(pick.ToString(), rules.KitOrFirst(pick.ToString()).Id);
                tried++;
                // Each part by itself: it changes something the player pays for, and something they gain.
                foreach (var one in c.Weapons[id].Slots.Keys.SelectMany(s => c.Fitting(id, s)).Distinct())
                {
                    var with = new GunChoice { Weapon = id, Ammo = ammo, Attachments = [one] };
                    var single = c.Weapons[id].Sidearm ? new Pick(usual.Primary, with, "armor.none") : new Pick(with, null, "armor.none");
                    var kit = rules.KitOrFirst(single.ToString());
                    Assert.Equal(single.ToString(), kit.Id);
                    var (w, plain) = (kit.Held(c.Weapons[id].Sidearm ? 1 : 0).Weapon, c.Weapons[id]);
                    Assert.True(w.WeightKg != plain.WeightKg, $"{one} weighs nothing on {id}");
                    Assert.InRange(w.AimTimeS, plain.AimTimeS * 0.7f, plain.AimTimeS * 1.6f);
                }
            }
        Assert.True(tried >= 12);
    }

    /// <summary>A longer barrel is a faster round, and that decides what it goes through.</summary>
    [Fact]
    public void ABarrelChangesWhatARoundGoesThrough()
    {
        var rules = Rules.Build(ConfigStore.Load(Shipped.Folder));
        Kit With(params string[] parts) => rules.KitOrFirst(new Pick(new() { Weapon = "weapon.harrow_carbine", Ammo = "ammo.light_rifle_ball", Attachments = parts }, null, "armor.none").ToString());
        var (stub, plain, longer) = (With("attachment.stub_barrel_light"), With(), With("attachment.long_barrel_light"));
        Assert.True(stub.MuzzleSpeed < plain.MuzzleSpeed - 40 && plain.MuzzleSpeed < longer.MuzzleSpeed - 60, $"{stub.MuzzleSpeed} {plain.MuzzleSpeed} {longer.MuzzleSpeed}");
        Assert.True(stub.Weapon.AimTimeS < plain.Weapon.AimTimeS && plain.Weapon.AimTimeS < longer.Weapon.AimTimeS);
        float Through(Kit k) => Ballistics.Penetration(k.Ammo, k.MuzzleSpeed);
        Assert.True(Through(longer) > Through(plain) * 1.15f, $"{Through(stub)} {Through(plain)} {Through(longer)}");
    }

    [Fact]
    public void ChangingWeaponDropsWhatDoesNotFit()
    {
        var c = Rules.Build(ConfigStore.Load(Shipped.Folder)).Catalog;
        var gun = c.Settle(new() { Weapon = "weapon.corvane_marksman", Ammo = "ammo.light_rifle_ap", Attachments = ["attachment.suppressor_light", "attachment.scope_3x"] });
        Assert.Equal("ammo.heavy_rifle_ball", gun.Ammo);
        Assert.Equal(["attachment.scope_3x"], gun.Attachments);
    }

    [Fact]
    public void ValuesAreClampedToTheirLimits()
    {
        var store = With("weapon.t", "\"extends\": [\"weapon.harrow_carbine\"], \"zoom\": 99");
        store.Add("l.json", "{\"id\": \"loadout.t\", " + Loadout("weapon.t") + "}");
        Assert.Equal(10, store.BuildKit("loadout.t").Weapon.Zoom);
    }

    [Fact]
    public void BrokenJsonNamesTheLine() =>
        Assert.StartsWith("x.json:3", Assert.Throws<ConfigException>(() => new ConfigStore().Add("x.json", "{\n\"id\": \"a\",\n\"b\": oops\n}")).Message);
}
