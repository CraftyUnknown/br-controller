namespace BRController.Core;

/// <summary>
/// Moves the in-game handle to a target using only key presses.
///
/// The game does not report where its handle is, so this keeps an estimate, which <see cref="HandleCorrector"/>
/// can check against the screen. Notched handles move one
/// step per tap; stepless handles move for as long as the key is held. Whenever the handle is sent to
/// an end stop it is pushed a little past it, which cancels any error built up by lag.
/// </summary>
public sealed class HandleDriver
{
    private const double OverTravelMs = 250;

    /// <summary>Estimated position of the power or brake part of the handle, in steps.</summary>
    private sealed class Track
    {
        public double Position;
        public int Steps = 1;
        public bool Notched;
        public double TravelMs = 1;
        /// <summary>The handle has been pushed against the end stop it is resting on.</summary>
        public bool AtStop = true;

        public double OverSteps => Notched ? 1 : OverTravelMs * Steps / TravelMs;
        public void Clamp() => Position = Math.Clamp(Position, 0, Steps);
    }

    private readonly record struct Move(GameAction Key, Track Track, int Direction, double Aim)
    {
        public bool IsDone => Direction > 0 ? Track.Position >= Aim : Track.Position <= Aim;
        public bool Continues(Move other) => Key == other.Key && Track == other.Track && Direction == other.Direction;
    }

    private readonly Track _power = new(), _brake = new();
    private Move? _move;
    private double _tapEnds, _idleUntil, _last;

    public double Power => Math.Clamp(_power.Position, 0, _power.Steps);
    public double Brake => Math.Clamp(_brake.Position, 0, _brake.Steps);
    public bool IsSyncing { get; private set; }

    /// <summary>A key is being pressed, or full brake is still being looked for.</summary>
    public bool IsBusy => _move is not null || IsSyncing;
    /// <summary>When the last key press ended (ms).</summary>
    public double IdleSince { get; private set; }

    /// <summary>Takes over a position that is known from elsewhere.</summary>
    public void Place(double power, double brake)
    {
        _move = null;
        (_power.Position, _brake.Position) = (power, brake);
        _power.AtStop = _brake.AtStop = true;
        IsSyncing = false;
    }

    /// <summary>
    /// Forgets the estimate and drives to full service brake, which can be reached for certain from
    /// anywhere, before following the lever again.
    /// </summary>
    public void Sync(TrainProfile train, bool powerIsOff = false)
    {
        _move = null;
        _power.Position = powerIsOff ? 0 : train.PowerSteps;
        _brake.Position = 0;
        _power.AtStop = _brake.AtStop = false;
        IsSyncing = true;
    }

    /// <summary>Lets go of the key now, e.g. when the game loses focus. The estimate is kept.</summary>
    public void Release(double now)
    {
        if (_move is { Track.Notched: true } tap) tap.Track.Position += tap.Direction; // the press already counted
        EndMove(now, 0);
    }

    /// <summary>Advances to <paramref name="now"/> (ms) and returns the key to hold, or null.</summary>
    public GameAction? Tick(double now, HandleTarget target, AppConfig config)
    {
        Configure(config.Train);
        var elapsed = Math.Max(0, now - _last);
        _last = now;
        if (IsSyncing) target = new(0, _brake.Steps);

        if (_move is { } move)
        {
            if (move.Track.Notched)
            {
                if (now < _tapEnds) return move.Key;
                move.Track.Position += move.Direction;
                Finish(move, now, config.GapMs);
                return null;
            }

            move.Track.Position += move.Direction * elapsed * move.Track.Steps / move.Track.TravelMs;
            // The lever may have moved meanwhile: keep holding only while that is still the right key.
            if (!move.IsDone && Next(target, config.GameHandle) is { } wanted && wanted.Continues(move))
            {
                _move = wanted;
                return move.Key;
            }
            Finish(move, now, config.GapMs);
            return null;
        }

        if (now < _idleUntil) return null;
        if (Next(target, config.GameHandle) is not { } next)
        {
            IsSyncing = false;
            return null;
        }
        next.Track.AtStop = false;
        _move = next;
        _tapEnds = now + config.TapMs;
        return next.Key;
    }

    private void Configure(TrainProfile t)
    {
        (_power.Steps, _power.Notched, _power.TravelMs) = (t.PowerSteps, t.PowerNotched, t.PowerTravelMs);
        (_brake.Steps, _brake.Notched, _brake.TravelMs) = (t.BrakeSteps, t.BrakeNotched, t.BrakeTravelMs);
    }

    private void Finish(Move move, double now, int gapMs)
    {
        var pastStop = move.Aim < 0 || move.Aim > move.Track.Steps;
        if (move.IsDone && pastStop) move.Track.AtStop = true;
        EndMove(now, gapMs);
    }

    private void EndMove(double now, int gapMs)
    {
        _power.Clamp();
        _brake.Clamp();
        _move = null;
        _idleUntil = now + gapMs;
        IdleSince = now;
    }

    private Move? Next(HandleTarget target, GameHandle handle)
    {
        var two = handle == GameHandle.TwoHandle;
        var power = Aim(_power, target.Power, two);
        var brake = Aim(_brake, target.Brake, two);

        // With separate handles the brake can go on before the power has finished coming off.
        if (two && brake.Direction > 0) return new(GameAction.BrakeApply, _brake, 1, brake.Aim);
        if (power.Direction < 0) return new(GameAction.ThrottleDown, _power, -1, power.Aim);
        if (brake.Direction > 0) return new(GameAction.ThrottleDown, _brake, 1, brake.Aim);
        if (brake.Direction < 0) return new(two ? GameAction.BrakeRelease : GameAction.ThrottleUp, _brake, -1, brake.Aim);
        if (power.Direction > 0) return new(GameAction.ThrottleUp, _power, 1, power.Aim);
        return null;
    }

    private static (int Direction, double Aim) Aim(Track track, int target, bool zeroIsStop)
    {
        target = Math.Min(target, track.Steps);
        double aim = target;
        if (!track.AtStop)
        {
            if (target == track.Steps) aim += track.OverSteps;
            else if (target == 0 && zeroIsStop) aim -= track.OverSteps;
        }
        // Stepless handles rarely land exactly; small errors between stops are not worth a key press.
        var tolerance = !track.Notched && target > 0 && target < track.Steps ? 0.2 : 0.001;
        var error = aim - track.Position;
        return (Math.Abs(error) <= tolerance ? 0 : Math.Sign(error), aim);
    }
}
