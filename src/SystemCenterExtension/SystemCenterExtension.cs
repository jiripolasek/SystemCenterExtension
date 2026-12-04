// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Runtime.InteropServices;
using Microsoft.CommandPalette.Extensions;

namespace JPSoftworks.SystemCenterExtension;

[Guid("6dd661eb-3f7e-407c-8a64-f013f4c649c2")]
public sealed partial class SystemCenterExtension : IExtension, IDisposable
{
    private readonly ICommandProvider _provider;
    private Action? _release;

    internal SystemCenterExtension(ICommandProvider provider, Action release)
    {
        this._provider = provider;
        this._release = release;
    }

    public object? GetProvider(ProviderType providerType)
    {
        return providerType == ProviderType.Commands && Volatile.Read(ref this._release) is not null ? this._provider : null;
    }

    public void Dispose()
    {
        this.Release();
        GC.SuppressFinalize(this);
    }

    ~SystemCenterExtension()
    {
        this.Release();
    }

    private void Release()
    {
        Interlocked.Exchange(ref this._release, null)?.Invoke();
    }
}
