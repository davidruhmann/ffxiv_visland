using System;

namespace visland.Helpers;

internal sealed class Throttle {
    private long _nextAllowed;

    public bool TryUse(int milliseconds) {
        var now = Environment.TickCount64;
        if (now < _nextAllowed)
            return false;
        _nextAllowed = now + milliseconds;
        return true;
    }
}
