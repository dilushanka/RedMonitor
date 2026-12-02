using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using RedMonitor.Core.Abstractions;
using RedMonitor.Core.Models;

namespace RedMonitor.Windows.Firewall;

/// <summary>
/// Manages RedMonitor-owned application firewall rules via user-mode Windows Filtering Platform (WFP).
/// All changes are transactional and scoped strictly to RedMonitor's dedicated provider and sublayer.
/// </summary>
public sealed partial class WfpFirewallManager : IFirewallManager
{
    private readonly ILogger<WfpFirewallManager>? _logger;

    public WfpFirewallManager(ILogger<WfpFirewallManager>? logger = null)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<bool> IsAvailableAsync(CancellationToken cancellationToken)
    {
        uint result = WfpNative.FwpmEngineOpen0(null, WfpNative.RpcCAuthnWinnt, IntPtr.Zero, IntPtr.Zero, out IntPtr engine);
        if (result == WfpNative.ErrorSuccess && engine != IntPtr.Zero)
        {
            _ = WfpNative.FwpmEngineClose0(engine);
            return Task.FromResult(true);
        }

        return Task.FromResult(false);
    }

    /// <inheritdoc />
    public Task ApplyRuleAsync(FirewallRuleRecord rule, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentException.ThrowIfNullOrWhiteSpace(rule.ExecutablePath);

        if (!rule.Enabled)
        {
            return RemoveRuleAsync(rule.Id, cancellationToken);
        }

        return Task.Run(() =>
        {
            uint openResult = WfpNative.FwpmEngineOpen0(null, WfpNative.RpcCAuthnWinnt, IntPtr.Zero, IntPtr.Zero, out IntPtr engine);
            if (openResult != WfpNative.ErrorSuccess)
            {
                throw new Win32Exception((int)openResult, $"Failed to open WFP engine (0x{openResult:X}).");
            }

            try
            {
                ExecuteInTransaction(engine, () =>
                {
                    EnsureProviderAndSubLayer(engine);

                    Guid[] layers = GetTargetLayers(rule.Direction);
                    uint appIdResult = WfpNative.FwpmGetAppIdFromFileName0(rule.ExecutablePath, out IntPtr appIdBlobPtr);
                    if (appIdResult != WfpNative.ErrorSuccess)
                    {
                        throw new Win32Exception((int)appIdResult, $"FwpmGetAppIdFromFileName0 failed for '{rule.ExecutablePath}' (0x{appIdResult:X}).");
                    }

                    IntPtr providerKeyPtr = Marshal.AllocHGlobal(Marshal.SizeOf<Guid>());
                    Marshal.StructureToPtr(WfpNative.RedMonitorProviderGuid, providerKeyPtr, false);

                    try
                    {
                        foreach (Guid layer in layers)
                        {
                            Guid filterKey = DeriveFilterKey(rule.Id, layer);
                            _ = WfpNative.FwpmFilterDeleteByKey0(engine, ref filterKey);

                            WfpNative.FwpmFilterCondition0 condition = new()
                            {
                                FieldKey = WfpNative.FwpmConditionAleAppId,
                                MatchType = WfpNative.FwpMatchEqual,
                                ConditionValue = new WfpNative.FwpValue0
                                {
                                    Type = WfpNative.FwpByteBlobType,
                                    ValuePtr = appIdBlobPtr
                                }
                            };

                            IntPtr condPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WfpNative.FwpmFilterCondition0>());
                            Marshal.StructureToPtr(condition, condPtr, false);

                            try
                            {
                                WfpNative.FwpmFilter0 filter = new()
                                {
                                    FilterKey = filterKey,
                                    DisplayData = new WfpNative.FwpmDisplayData0
                                    {
                                        Name = $"RedMonitor Rule ({Path.GetFileName(rule.ExecutablePath)})",
                                        Description = $"RedMonitor {rule.Action} {rule.Direction} rule"
                                    },
                                    Flags = WfpNative.FwpmFilterFlagPersistent,
                                    ProviderKey = providerKeyPtr,
                                    LayerKey = layer,
                                    SubLayerKey = WfpNative.RedMonitorSubLayerGuid,
                                    Weight = new WfpNative.FwpValue0 { Type = WfpNative.FwpUint8, ValuePtr = new IntPtr(10) },
                                    NumFilterConditions = 1,
                                    FilterCondition = condPtr,
                                    Action = new WfpNative.FwpmAction0
                                    {
                                        Type = rule.Action == FirewallAction.Block ? WfpNative.FwpActionBlock : WfpNative.FwpActionPermit
                                    }
                                };

                                uint addRes = WfpNative.FwpmFilterAdd0(engine, ref filter, IntPtr.Zero, out _);
                                if (addRes != WfpNative.ErrorSuccess)
                                {
                                    throw new Win32Exception((int)addRes, $"FwpmFilterAdd0 failed (0x{addRes:X}).");
                                }
                            }
                            finally
                            {
                                Marshal.FreeHGlobal(condPtr);
                            }
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(providerKeyPtr);
                        WfpNative.FwpmFreeMemory0(ref appIdBlobPtr);
                    }
                });
            }
            finally
            {
                _ = WfpNative.FwpmEngineClose0(engine);
            }
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task RemoveRuleAsync(Guid ruleId, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            uint openResult = WfpNative.FwpmEngineOpen0(null, WfpNative.RpcCAuthnWinnt, IntPtr.Zero, IntPtr.Zero, out IntPtr engine);
            if (openResult != WfpNative.ErrorSuccess)
            {
                throw new Win32Exception((int)openResult, $"Failed to open WFP engine (0x{openResult:X}).");
            }

            try
            {
                ExecuteInTransaction(engine, () =>
                {
                    foreach (Guid layer in GetTargetLayers(FirewallDirection.Both))
                    {
                        Guid filterKey = DeriveFilterKey(ruleId, layer);
                        _ = WfpNative.FwpmFilterDeleteByKey0(engine, ref filterKey);
                    }
                });
            }
            finally
            {
                _ = WfpNative.FwpmEngineClose0(engine);
            }
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<int> RemoveAllRedMonitorRulesAsync(CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            uint openResult = WfpNative.FwpmEngineOpen0(null, WfpNative.RpcCAuthnWinnt, IntPtr.Zero, IntPtr.Zero, out IntPtr engine);
            if (openResult != WfpNative.ErrorSuccess)
            {
                throw new Win32Exception((int)openResult, $"Failed to open WFP engine (0x{openResult:X}).");
            }

            int removedCount = 0;
            try
            {
                ExecuteInTransaction(engine, () =>
                {
                    uint enumRes = WfpNative.FwpmFilterCreateEnumHandle0(engine, IntPtr.Zero, out IntPtr enumHandle);
                    if (enumRes != WfpNative.ErrorSuccess)
                    {
                        throw new Win32Exception((int)enumRes, $"FwpmFilterCreateEnumHandle0 failed (0x{enumRes:X}).");
                    }

                    try
                    {
                        List<Guid> keysToDelete = [];
                        while (true)
                        {
                            uint nextRes = WfpNative.FwpmFilterEnum0(engine, enumHandle, 128, out IntPtr entriesPtr, out uint count);
                            if (nextRes != WfpNative.ErrorSuccess || count == 0)
                            {
                                break;
                            }

                            try
                            {
                                for (int i = 0; i < count; i++)
                                {
                                    IntPtr filterPtr = Marshal.ReadIntPtr(entriesPtr, i * IntPtr.Size);
                                    WfpNative.FwpmFilter0 filter = Marshal.PtrToStructure<WfpNative.FwpmFilter0>(filterPtr);
                                    if (filter.ProviderKey != IntPtr.Zero)
                                    {
                                        Guid providerGuid = Marshal.PtrToStructure<Guid>(filter.ProviderKey);
                                        if (providerGuid == WfpNative.RedMonitorProviderGuid)
                                        {
                                            keysToDelete.Add(filter.FilterKey);
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                WfpNative.FwpmFreeMemory0(ref entriesPtr);
                            }
                        }

                        foreach (Guid key in keysToDelete)
                        {
                            Guid mutableKey = key;
                            if (WfpNative.FwpmFilterDeleteByKey0(engine, ref mutableKey) == WfpNative.ErrorSuccess)
                            {
                                removedCount++;
                            }
                        }
                    }
                    finally
                    {
                        _ = WfpNative.FwpmFilterDestroyEnumHandle0(engine, enumHandle);
                    }
                });

                if (_logger is not null)
                {
                    LogRecoveredRules(_logger, removedCount);
                }

                return removedCount;
            }
            finally
            {
                _ = WfpNative.FwpmEngineClose0(engine);
            }
        }, cancellationToken);
    }

    private static void ExecuteInTransaction(IntPtr engine, Action action)
    {
        uint beginRes = WfpNative.FwpmTransactionBegin0(engine, 0);
        if (beginRes != WfpNative.ErrorSuccess)
        {
            throw new Win32Exception((int)beginRes, $"FwpmTransactionBegin0 failed (0x{beginRes:X}).");
        }

        try
        {
            action();
            uint commitRes = WfpNative.FwpmTransactionCommit0(engine);
            if (commitRes != WfpNative.ErrorSuccess)
            {
                throw new Win32Exception((int)commitRes, $"FwpmTransactionCommit0 failed (0x{commitRes:X}).");
            }
        }
        catch
        {
            _ = WfpNative.FwpmTransactionAbort0(engine);
            throw;
        }
    }

    private static void EnsureProviderAndSubLayer(IntPtr engine)
    {
        Guid providerKey = WfpNative.RedMonitorProviderGuid;
        if (WfpNative.FwpmProviderGetByKey0(engine, ref providerKey, out IntPtr existingProvider) == WfpNative.ErrorSuccess)
        {
            WfpNative.FwpmFreeMemory0(ref existingProvider);
        }
        else
        {
            WfpNative.FwpmProvider0 provider = new()
            {
                ProviderKey = WfpNative.RedMonitorProviderGuid,
                DisplayData = new WfpNative.FwpmDisplayData0
                {
                    Name = "RedMonitor Firewall Provider",
                    Description = "Dedicated provider for RedMonitor application firewall rules"
                },
                Flags = WfpNative.FwpmProviderFlagPersistent
            };

            uint addProviderRes = WfpNative.FwpmProviderAdd0(engine, ref provider, IntPtr.Zero);
            if (addProviderRes != WfpNative.ErrorSuccess)
            {
                throw new Win32Exception((int)addProviderRes, $"FwpmProviderAdd0 failed (0x{addProviderRes:X}).");
            }
        }

        Guid subLayerKey = WfpNative.RedMonitorSubLayerGuid;
        if (WfpNative.FwpmSubLayerGetByKey0(engine, ref subLayerKey, out IntPtr existingSubLayer) == WfpNative.ErrorSuccess)
        {
            WfpNative.FwpmFreeMemory0(ref existingSubLayer);
        }
        else
        {
            IntPtr providerPtr = Marshal.AllocHGlobal(Marshal.SizeOf<Guid>());
            Marshal.StructureToPtr(WfpNative.RedMonitorProviderGuid, providerPtr, false);
            try
            {
                WfpNative.FwpmSubLayer0 subLayer = new()
                {
                    SubLayerKey = WfpNative.RedMonitorSubLayerGuid,
                    DisplayData = new WfpNative.FwpmDisplayData0
                    {
                        Name = "RedMonitor Firewall SubLayer",
                        Description = "Dedicated sublayer for RedMonitor application firewall rules"
                    },
                    Flags = WfpNative.FwpmSublayerFlagPersistent,
                    ProviderKey = providerPtr,
                    Weight = 0x8000
                };

                uint addSubRes = WfpNative.FwpmSubLayerAdd0(engine, ref subLayer, IntPtr.Zero);
                if (addSubRes != WfpNative.ErrorSuccess)
                {
                    throw new Win32Exception((int)addSubRes, $"FwpmSubLayerAdd0 failed (0x{addSubRes:X}).");
                }
            }
            finally
            {
                Marshal.FreeHGlobal(providerPtr);
            }
        }
    }

    private static Guid[] GetTargetLayers(FirewallDirection direction) => direction switch
    {
        FirewallDirection.Outbound => [WfpNative.FwpmLayerAleAuthConnectV4, WfpNative.FwpmLayerAleAuthConnectV6],
        FirewallDirection.Inbound => [WfpNative.FwpmLayerAleAuthRecvAcceptV4, WfpNative.FwpmLayerAleAuthRecvAcceptV6],
        _ =>
        [
            WfpNative.FwpmLayerAleAuthConnectV4,
            WfpNative.FwpmLayerAleAuthConnectV6,
            WfpNative.FwpmLayerAleAuthRecvAcceptV4,
            WfpNative.FwpmLayerAleAuthRecvAcceptV6
        ]
    };

    private static Guid DeriveFilterKey(Guid ruleId, Guid layerGuid)
    {
        Span<byte> input = stackalloc byte[32];
        ruleId.TryWriteBytes(input[..16]);
        layerGuid.TryWriteBytes(input[16..]);
        byte[] hash = SHA256.HashData(input);
        return new Guid(hash.AsSpan(0, 16));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed {Count} RedMonitor WFP filters during recovery.")]
    private static partial void LogRecoveredRules(ILogger logger, int count);
}
