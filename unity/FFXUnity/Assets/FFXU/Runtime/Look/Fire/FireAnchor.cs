// FFXU (lane B97, torch-bob): stable time-based anchoring for Remastered fires.
// Fixed torches, braziers and campfires settle onto their card's stable bottom and hold still at every game speed
// and frame rate; fires whose emitter genuinely moves (e.g. a carried torch) unlock and follow with frame-rate-
// independent exponential smoothing, then re-lock when they come to rest.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Looks.Fire
{
    internal struct FireObservation
    {
        public Vector3 Base;
        public float MinY;
        public float CenterY;
        public float BaseOffsetY;
        public float Radius;
        public float Height;
        public FireLookMetrics Look;
        public bool HasLook;

        internal static FireObservation FromBounds(Vector3 min, Vector3 max, float baseFraction, float radius, float height)
        {
            float spanY = max.y - min.y;
            float offsetY = spanY * baseFraction;
            return new FireObservation
            {
                Base = new Vector3((min.x + max.x) * 0.5f, min.y + offsetY, (min.z + max.z) * 0.5f),
                MinY = min.y,
                CenterY = (min.y + max.y) * 0.5f,
                BaseOffsetY = offsetY,
                Radius = radius,
                Height = height
            };
        }
    }

    internal enum FireAnchorState : byte
    {
        Unset = 0,
        Settling = 1,
        Locked = 2,
        Moving = 3
    }

    /// <summary>
    /// Tracks one Remastered fire's world base and size across captures and frames.
    /// Zero allocations; all smoothing and timers are strictly time-based so 60 fps and 240 fps agree.
    /// </summary>
    internal struct FireAnchor
    {
        /// <summary>Game-time seconds spent finding the stable bottom of a new or newly-stopped fire before locking.</summary>
        internal const float SettleSeconds = 0.65f;
        /// <summary>Upper bound on settling time if the bottom keeps inching down at the end of <see cref="SettleSeconds"/>.</summary>
        internal const float MaxSettleSeconds = 1.15f;
        /// <summary>Consecutive game-time seconds an observation must stay outside the fixed envelope to unlock into Moving.</summary>
        internal const float MoveConfirmSeconds = 0.20f;
        /// <summary>Game-time window for comparing consecutive time-averaged positions while Moving before entering Settling.</summary>
        internal const float RestEpochSeconds = 0.35f;
        /// <summary>Exponential time constant (seconds) while settling.</summary>
        internal const float SettleSmoothTau = 0.15f;
        /// <summary>Exponential time constant (seconds) while following a moving emitter.</summary>
        internal const float MoveSmoothTau = 0.05f;

        private FireAnchorState _state;
        private Vector3 _base;
        private float _radius;
        private float _height;
        private float _minY;
        private float _targetMinY;
        private float _offsetY;
        private float _anchorX;
        private float _anchorZ;
        private float _centerY;
        private float _settleRefX;
        private float _settleRefZ;
        private float _settleRefCenterY;
        private float _lateMinY;
        private bool _hasLateMinY;
        private float _settleElapsed;
        private float _outsideElapsed;
        private float _epochTime;
        private float _epochSumX;
        private float _epochSumZ;
        private float _epochSumY;
        private bool _hasPrevEpoch;
        private float _prevMeanX;
        private float _prevMeanZ;
        private float _prevMeanY;
        private FireObservation _latest;
        private bool _hasLatest;
        private bool _latchBottom;

        internal FireAnchorState State => _state;
        internal bool IsInitialized => _state != FireAnchorState.Unset;
        internal Vector3 Base => _base;
        internal float Radius => _radius;
        internal float Height => _height;

        internal void Reset()
        {
            this = default;
        }

        /// <summary>
        /// Exact exponential smoothing factor <c>1 - exp(-dt / tau)</c>: applying N substeps of <c>dt / N</c>
        /// produces the same result as one step of <c>dt</c> (invariant between 60 fps and 240 fps).
        /// </summary>
        internal static float SmoothAlpha(float dt, float tau)
        {
            if (!(dt > 0f) || float.IsInfinity(dt)) return 0f;
            if (tau <= 0f) return 1f;
            return 1f - Mathf.Exp(-dt / tau);
        }

        /// <summary>Records the newest raw capture measurement for this fire.</summary>
        internal void Observe(in FireObservation obs, bool latchBottom = true)
        {
            _latest = obs;
            _hasLatest = true;
            _latchBottom = latchBottom;

            if (_state == FireAnchorState.Unset)
            {
                _state = FireAnchorState.Settling;
                _anchorX = obs.Base.x;
                _anchorZ = obs.Base.z;
                _centerY = obs.CenterY;
                _settleRefX = _anchorX;
                _settleRefZ = _anchorZ;
                _settleRefCenterY = _centerY;
                _minY = obs.MinY;
                _targetMinY = obs.MinY;
                _hasLateMinY = false;
                _offsetY = obs.BaseOffsetY;
                _radius = obs.Radius;
                _height = obs.Height;
                _base = new Vector3(_anchorX, _minY + _offsetY, _anchorZ);
                _settleElapsed = 0f;
                _outsideElapsed = 0f;
                _epochTime = 0f;
                _hasPrevEpoch = false;
                return;
            }

            if (_state == FireAnchorState.Settling && _latchBottom && !IsOutsideEnvelope(obs, _settleRefX, _settleRefZ, _settleRefCenterY, _radius, _height))
            {
                // Rising-particle torches spawn at the bowl (low minY) and climb upward each game update.
                // Latch downward toward the lowest plausible bottom seen during settle, never upward with rising puffs.
                float maxDrop = Mathf.Max(4.0f, Mathf.Max(_height, obs.Height) * 0.75f);
                if (obs.MinY < _targetMinY && _targetMinY - obs.MinY <= maxDrop)
                    _targetMinY = obs.MinY;
                if (_settleElapsed >= SettleSeconds * 0.45f && (!_hasLateMinY || obs.MinY < _lateMinY))
                {
                    _lateMinY = obs.MinY;
                    _hasLateMinY = true;
                }
            }
        }

        /// <summary>Advances settling, move detection, and time-based smoothing by <paramref name="dt"/> seconds.</summary>
        internal void Step(float dt)
        {
            if (_state == FireAnchorState.Unset || !_hasLatest || !(dt > 0f) || float.IsInfinity(dt)) return;

            if (_state == FireAnchorState.Settling)
            {
                if (IsOutsideEnvelope(_latest, _settleRefX, _settleRefZ, _settleRefCenterY, _radius, _height))
                {
                    _outsideElapsed += dt;
                    if (_outsideElapsed >= MoveConfirmSeconds)
                    {
                        float leftover = _outsideElapsed - MoveConfirmSeconds;
                        EnterMoving();
                        if (leftover > 0f) StepMoving(leftover);
                    }
                    return;
                }

                _outsideElapsed = 0f;
                _settleElapsed += dt;
                if (_latchBottom && _settleElapsed >= SettleSeconds * 0.45f && (!_hasLateMinY || _latest.MinY < _lateMinY))
                {
                    _lateMinY = _latest.MinY;
                    _hasLateMinY = true;
                }

                float a = SmoothAlpha(dt, SettleSmoothTau);
                _anchorX = Mathf.Lerp(_anchorX, _latest.Base.x, a);
                _anchorZ = Mathf.Lerp(_anchorZ, _latest.Base.z, a);
                _centerY = Mathf.Lerp(_centerY, _latest.CenterY, a);
                if (_latchBottom)
                {
                    _minY = Mathf.Lerp(_minY, _targetMinY, a);
                }
                else
                {
                    _minY = Mathf.Lerp(_minY, _latest.MinY, a);
                    _targetMinY = _minY;
                }
                _offsetY = Mathf.Lerp(_offsetY, _latest.BaseOffsetY, a);
                _radius = Mathf.Lerp(_radius, _latest.Radius, a);
                _height = Mathf.Lerp(_height, _latest.Height, a);
                _base = new Vector3(_anchorX, _minY + _offsetY, _anchorZ);

                if ((_settleElapsed >= SettleSeconds && Mathf.Abs(_minY - _targetMinY) <= 0.01f)
                    || _settleElapsed >= MaxSettleSeconds)
                {
                    // If the emitter rose monotonically while settling (late-window MinY stayed above the early
                    // latched floor AND CenterY genuinely climbed), re-settle at the higher bowl instead of locking low.
                    if (_latchBottom && _hasLateMinY && _lateMinY > _targetMinY + 0.35f && (_centerY - _settleRefCenterY) > 0.35f)
                    {
                        _minY = _latest.MinY;
                        _targetMinY = _latest.MinY;
                        _settleRefX = _anchorX;
                        _settleRefZ = _anchorZ;
                        _settleRefCenterY = _centerY;
                        _hasLateMinY = false;
                        _settleElapsed = 0f;
                        _base = new Vector3(_anchorX, _minY + _offsetY, _anchorZ);
                        return;
                    }
                    _minY = _targetMinY;
                    _base = new Vector3(_anchorX, _minY + _offsetY, _anchorZ);
                    _state = FireAnchorState.Locked;
                }
                return;
            }

            if (_state == FireAnchorState.Locked)
            {
                if (!IsOutsideEnvelope(_latest, _anchorX, _anchorZ, _centerY, _radius, _height))
                {
                    _outsideElapsed = 0f;
                    return;
                }

                _outsideElapsed += dt;
                if (_outsideElapsed >= MoveConfirmSeconds)
                {
                    float leftover = _outsideElapsed - MoveConfirmSeconds;
                    EnterMoving();
                    if (leftover > 0f) StepMoving(leftover);
                }
                return;
            }

            // State == Moving
            StepMoving(dt);
        }

        private void EnterMoving()
        {
            _state = FireAnchorState.Moving;
            _outsideElapsed = 0f;
            _epochTime = 0f;
            _epochSumX = 0f;
            _epochSumZ = 0f;
            _epochSumY = 0f;
            _hasPrevEpoch = false;
            _targetMinY = _minY;
        }

        private void StepMoving(float dt)
        {
            float a = SmoothAlpha(dt, MoveSmoothTau);
            _anchorX = Mathf.Lerp(_anchorX, _latest.Base.x, a);
            _anchorZ = Mathf.Lerp(_anchorZ, _latest.Base.z, a);
            _centerY = Mathf.Lerp(_centerY, _latest.CenterY, a);
            // Always track MinY directly (both up and down) while translating so a rising emitter never locks low.
            _minY = Mathf.Lerp(_minY, _latest.MinY, a);
            _offsetY = Mathf.Lerp(_offsetY, _latest.BaseOffsetY, a);
            _radius = Mathf.Lerp(_radius, _latest.Radius, a);
            _height = Mathf.Lerp(_height, _latest.Height, a);
            _base = new Vector3(_anchorX, _minY + _offsetY, _anchorZ);

            // Wait for large catch-up jumps to settle before measuring rest epochs so epoch 1 is not skewed.
            float catchH = Mathf.Max(0.75f, _radius * 0.45f);
            float catchV = Mathf.Max(2.50f, _height * 0.45f);
            float lx = _latest.Base.x - _anchorX;
            float lz = _latest.Base.z - _anchorZ;
            if (lx * lx + lz * lz > catchH * catchH || Mathf.Abs(_latest.CenterY - _centerY) > catchV)
            {
                _epochTime = 0f;
                _epochSumX = 0f;
                _epochSumZ = 0f;
                _epochSumY = 0f;
                _hasPrevEpoch = false;
                return;
            }

            // Compare time-weighted means over consecutive RestEpochSeconds windows: filters periodic puff sawtooths
            // (so 1.4-1.9 u Kilika torches always re-lock at rest) while detecting slow continuous walks/lifts cleanly.
            _epochTime += dt;
            _epochSumX += _anchorX * dt;
            _epochSumZ += _anchorZ * dt;
            _epochSumY += _centerY * dt;

            if (_epochTime >= RestEpochSeconds)
            {
                float inv = 1f / _epochTime;
                float mx = _epochSumX * inv;
                float mz = _epochSumZ * inv;
                float my = _epochSumY * inv;
                _epochTime = 0f;
                _epochSumX = 0f;
                _epochSumZ = 0f;
                _epochSumY = 0f;

                if (_hasPrevEpoch)
                {
                    float restH = Mathf.Max(0.24f, _radius * 0.12f);
                    float restV = Mathf.Clamp(_height * 0.06f, 0.45f, 0.85f);
                    float dx = mx - _prevMeanX;
                    float dz = mz - _prevMeanZ;
                    float dy = Mathf.Abs(my - _prevMeanY);
                    if (dx * dx + dz * dz <= restH * restH && dy <= restV)
                    {
                        // Emitter is genuinely at rest: enter Settling at the resting mean so bowl latching
                        // happens cleanly over the resting puff cycle before re-locking.
                        _state = FireAnchorState.Settling;
                        _targetMinY = _latchBottom ? Mathf.Min(_minY, _latest.MinY) : _minY;
                        _settleRefX = mx;
                        _settleRefZ = mz;
                        _settleRefCenterY = my;
                        _centerY = my;
                        _hasLateMinY = false;
                        _settleElapsed = 0f;
                        _outsideElapsed = 0f;
                        return;
                    }
                }

                _hasPrevEpoch = true;
                _prevMeanX = mx;
                _prevMeanZ = mz;
                _prevMeanY = my;
            }
        }

        /// <summary>
        /// Checks whether an observation has moved outside the stationary envelope around
        /// (<paramref name="refX"/>, <paramref name="refCenterY"/>, <paramref name="refZ"/>).
        /// Uses vertical midpoint (<see cref="FireObservation.CenterY"/>) rather than raw <c>MinY</c> so large
        /// pulsing/rotating brazier cards (e.g. Kilika temple <c>klyt05-fp8/fp9</c>, whose height breathes 10–29 u
        /// around a fixed centre) never false-unlock, while a genuinely lifted or lowered emitter moves both
        /// <c>MinY</c> and <c>CenterY</c> together and unlocks promptly.
        /// </summary>
        internal static bool IsOutsideEnvelope(in FireObservation obs, float refX, float refZ, float refCenterY, float radius, float height)
        {
            float horizTol = Mathf.Max(1.25f, radius * 0.70f);
            float dx = obs.Base.x - refX;
            float dz = obs.Base.z - refZ;
            if (dx * dx + dz * dz > horizTol * horizTol) return true;

            float vertTol = Mathf.Max(2.5f, height * 0.45f);
            return Mathf.Abs(obs.CenterY - refCenterY) > vertTol;
        }
    }
}
