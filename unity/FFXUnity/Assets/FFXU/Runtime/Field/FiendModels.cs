// FFXU (lane mp-fiends-host): the monster models the fiends of mods are drawn with. A mod may go through every monster of the
// game, so only a few are read at a time and only so many are kept: what no figure uses goes, the longest unused first.
// They are imports of their own, not the ones ClassicLibrary shares with battles and previews: those are never unloaded, and
// whoever else shows one would lose it when it is given back here.
#nullable enable
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace FFXU.Runtime.Field
{
    /// <summary>Main thread only.</summary>
    internal sealed class FiendModels
    {
        /// <summary>Models read at once (each has a thread of the native importer to itself at first), and models in memory,
        /// those being read included. More than <see cref="RemoteFigures.MaxFiends"/>, so a figure that changes finds room.</summary>
        internal const int MostImports = 4, MostKept = 32;

        /// <summary>Where the models come from (the tests have their own).</summary>
        internal interface ISource
        {
            /// <summary>The game has no such model, or it could not be imported.</summary>
            bool Failed(string model);
            /// <summary>Starts reading the model; null while its file is still being made: ask again.</summary>
            Task<ClassicLibrary.Asset?>? Load(string model);
            void Unload(string model, ClassicLibrary.Asset asset);
        }

        internal sealed class OfLibrary : ISource
        {
            public readonly ClassicLibrary Library;
            public OfLibrary(ClassicLibrary library) { Library = library; }
            public bool Failed(string model) => Library.Failed("chr", model);
            public Task<ClassicLibrary.Asset?>? Load(string model) => Library.LoadOwn("chr", model, quiet: true);
            public void Unload(string model, ClassicLibrary.Asset asset) => asset.Dispose();
        }

        private enum State { Waiting, Importing, Loaded, Failed }

        /// <summary>One monster's model, shared by the figures that show it.</summary>
        internal sealed class Model
        {
            public readonly string Name;
            private readonly FiendModels _owner;
            private State _state;
            private int _users;
            private long _used;
            private Task<ClassicLibrary.Asset?>? _load;
            private FiendSeat? _seat;

            private Model(FiendModels owner, string name) { _owner = owner; Name = name; }

            /// <summary>Its turn to be read has not come.</summary>
            public bool Waiting => _state == State.Waiting;
            public bool Failed => _state == State.Failed;
            /// <summary>The model once it is read. Not to be used after <see cref="Release"/>.</summary>
            public ClassicLibrary.Asset? Asset { get; private set; }

            /// <summary>How it stands on the ground in <paramref name="stance"/>, found once for all its figures.</summary>
            public FiendSeat SeatFor(ReserveIdle.Clip? stance) =>
                _seat != null && _seat.OfStance == (stance != null) ? _seat : _seat = new FiendSeat(stance);

            /// <summary>A figure has no more use for it; once for each <see cref="Take"/>, after its instances are gone.</summary>
            public void Release()
            {
                if (_users == 0 || --_users > 0) return;
                _used = ++_owner._clock;
                if (_state is State.Waiting or State.Failed) _owner._models.Remove(this);
                else if (_owner._disposed) End();
            }

            internal static Model Take(FiendModels owner, string name)
            {
                Model? m = null;
                for (int i = 0; i < owner._models.Count && m == null; i++) if (owner._models[i].Name == name) m = owner._models[i];
                if (m == null) owner._models.Add(m = new Model(owner, name));
                m._users++;
                return m;
            }

            internal bool Is(bool loaded) => _state == (loaded ? State.Loaded : State.Importing);
            internal bool Unused => _users == 0;
            internal long Used => _used;

            internal void Begin()
            {
                _state = State.Importing;
                Look();
            }

            /// <summary>Goes on with reading it.</summary>
            internal void Look()
            {
                if (_load == null)
                {
                    if (_owner._source.Failed(Name)) { _state = State.Failed; return; }
                    _load = _owner._source.Load(Name);
                }
                if (_load is not { IsCompleted: true }) return;
                Asset = _load.IsCompletedSuccessfully ? _load.Result : null;
                _load = null;
                _state = Asset != null ? State.Loaded : State.Failed;
            }

            /// <summary>Gives the model back, one still being read as soon as it is there.</summary>
            internal void End()
            {
                _owner._models.Remove(this);
                if (_load is { IsCompleted: true }) Look();
                if (Asset is { } asset)
                {
                    Asset = null;
                    _owner._source.Unload(Name, asset);
                }
                else if (_load != null)
                {
                    _load.ContinueWith(t => { if (t.IsCompletedSuccessfully && t.Result is { } late) _owner._source.Unload(Name, late); },
                        CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously,
                        SynchronizationContext.Current != null ? TaskScheduler.FromCurrentSynchronizationContext() : TaskScheduler.Current);
                }
                _load = null;
                _state = State.Failed;
            }
        }

        private readonly ISource _source;
        /// <summary>In the order they were asked for.</summary>
        private readonly List<Model> _models = new List<Model>();
        private long _clock;
        private bool _disposed;

        public FiendModels(ISource source) { _source = source; }

        /// <summary>Whether its models are of this library.</summary>
        public bool Of(ClassicLibrary library) => _source is OfLibrary s && ReferenceEquals(s.Library, library);

        /// <summary>Models in memory, and models being read.</summary>
        internal int Kept => Count(true);
        internal int Importing => Count(false);

        private int Count(bool loaded)
        {
            int n = 0;
            for (int i = 0; i < _models.Count; i++) if (_models[i].Is(loaded)) n++;
            return n;
        }

        /// <summary>A model for one figure, until it calls <see cref="Model.Release"/>. It is read when its turn comes (<see cref="Step"/>).</summary>
        public Model Take(string name) => Model.Take(this, name);

        /// <summary>Once a frame: goes on with the models being read and begins the next ones there is room for.</summary>
        public void Step()
        {
            for (int i = _models.Count - 1; i >= 0; i--)
            {
                var m = _models[i];
                if (!m.Is(loaded: false)) continue;
                m.Look();
                if (m.Failed && m.Unused) _models.RemoveAt(i);
            }
            if (_disposed) return;
            int importing = Importing, kept = Kept;
            for (int i = 0; i < _models.Count && importing < MostImports; i++)
            {
                var next = _models[i];
                if (!next.Waiting) continue;
                if (kept + importing >= MostKept)
                {
                    if (LongestUnused() is not { } old) return; // all of them are shown: one is given back when a figure changes
                    if (_models.IndexOf(old) < i) i--;
                    old.End();
                    kept--;
                }
                next.Begin();
                importing++;
            }
        }

        private Model? LongestUnused()
        {
            Model? found = null;
            for (int i = 0; i < _models.Count; i++)
            {
                var m = _models[i];
                if (m.Is(loaded: true) && m.Unused && (found == null || m.Used < found.Used)) found = m;
            }
            return found;
        }

        /// <summary>
        /// Gives back every model no figure uses. One still being read stays until it is there (<see cref="Step"/> goes on with it):
        /// its thread runs on whoever asked, and a mod that makes and removes a fiend in turn is held to the same few.
        /// </summary>
        public void Forget()
        {
            for (int i = _models.Count - 1; i >= 0; i--)
                if (_models[i].Is(loaded: true) && _models[i].Unused) _models[i].End();
        }

        /// <summary>The end: what is not used goes now, the rest as the figures let go of it.</summary>
        public void Dispose()
        {
            _disposed = true;
            for (int i = _models.Count - 1; i >= 0; i--) if (_models[i].Unused) _models[i].End();
        }
    }
}
