// ------------------------------------------------------------
// Copyright (c) Jiri Polasek. All rights reserved.
// ------------------------------------------------------------

using WinRT;

namespace JPSoftworks.SystemCenterExtension;

internal readonly ref struct WinRtString(string value)
{
    internal nint Handle { get; } = MarshalString.FromManaged(value);

    public void Dispose()
    {
        MarshalString.DisposeAbi(this.Handle);
    }
}
