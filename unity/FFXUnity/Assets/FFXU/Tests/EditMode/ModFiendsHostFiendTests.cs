// FFXU (lane mp-fiends-host): mod API 68 tests: fiends for ffxu.field.figure: what is made, refused and an error, and that
// an older mod sees none of it.
#nullable enable
using FFXU.Runtime.Field;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [Test]
        public void ModFiendsHostAModAtApi67MakesNoFiend()
        {
            Assert.That(RunFigureMod("fiend67", "ffxu.log(tostring(pcall(ffxu.field.figure, { fiend = 9 })))", 67), Is.EqualTo("false"));
            Assert.That(RemoteFigures.All, Is.Empty);
        }

        [TestCase("ffxu.field.figure{ fiend = 'm001' }")]
        [TestCase("ffxu.field.figure{ fiend = '../../x' }")]
        [TestCase("ffxu.field.figure{ fiend = {} }")]
        [TestCase("ffxu.field.figure{ fiend = 1, model = 1 }")]
        [TestCase("ffxu.field.figure{ }")]
        public void ModFiendsHostAFiendThatIsNoNumberIsAnError(string lua)
        {
            Write("bad68", lua, Toml("bad68", 68));
            var host = Load();
            Assert.That(host.Find("bad68").Running, Is.False);
            Assert.That(host.Find("bad68").Error, Does.Contain("ffxu.field.figure: "));
            Assert.That(RemoteFigures.All, Is.Empty);
            host.UnloadAll();
        }

        [Test]
        public void ModFiendsHostAFiendIsAFigureLikeTheOthers()
        {
            RemoteFigures.ClockForTest = () => 5000;
            Write("fiends", @"
                local f = ffxu.field.figure{ fiend = 9, name = 'Dingo', color = 0xFF000080 }
                local ok = f:pose{ t = 100, room = 20, x = 1, y = 2, z = 3, facing = 0.5, speed = 12 }
                local set = f:set{ fiend = 10, visible = false }
                ffxu.log(tostring(ok) .. ' ' .. tostring(set))", Toml("fiends", 68));
            var host = Load();
            Assert.That(host.Find("fiends").Running, Is.True, host.Find("fiends").Error);
            Assert.That(LastLine(_services, "fiends"), Is.EqualTo("true true"));
            var f = RemoteFigures.All[0];
            Assert.That((f.Fiend, f.Model, f.Name, f.Visible, f.Playout.Count), Is.EqualTo((10, 0, "Dingo", false, 1)));
            host.UnloadAll();
            Assert.That(RemoteFigures.All, Is.Empty, "a stopped mod's fiends go with it");
        }

        [Test]
        public void ModFiendsHostRefusalsSayWhyAndChangeNothing()
        {
            Assert.That(RunFigureMod("no68", @"
                local out = {}
                local function say(a, why) out[#out + 1] = tostring(a) .. ':' .. tostring(why) end
                for _, bad in ipairs({ 0, -1, 1.5, 1000, 1e300, 0/0, math.huge }) do say(ffxu.field.figure{ fiend = bad }) end
                local f, p = ffxu.field.figure{ fiend = 1 }, ffxu.field.figure{ model = 1 }
                say(f:set{ fiend = 1000, name = 'x' })
                say(f:set{ model = 1 })
                say(p:set{ fiend = 1 })
                local n = {}
                for i, s in ipairs(out) do n[s] = (n[s] or 0) + 1 end
                ffxu.log(n['nil:fiend must be 1 to 999'] .. ' ' .. out[8] .. ' ' .. out[9] .. ' ' .. out[10])", 68),
                Is.EqualTo("7 false:fiend must be 1 to 999 false:this figure is a fiend false:this figure is a party member"));
        }

        [Test]
        public void ModFiendsHostSixteenFiendsAModBesideItsEightPartyMembers()
        {
            Assert.That(RunFigureMod("many68", @"
                local all, party = {}, {}
                for i = 1, 16 do all[i] = assert(ffxu.field.figure{ fiend = i }) end
                local f, why = ffxu.field.figure{ fiend = 1 }
                for i = 1, 8 do party[i] = assert(ffxu.field.figure{ model = 1 }) end
                all[3]:remove()
                ffxu.log(tostring(f) .. ' ' .. why .. ' ' .. type(ffxu.field.figure{ fiend = 1 }))", 68), Is.EqualTo("nil too many figures table"));
        }
    }
}
