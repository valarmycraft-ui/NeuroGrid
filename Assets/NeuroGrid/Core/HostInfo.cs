#nullable enable
using System;

namespace NeuroGrid.Core
{
    public readonly struct HostId : IEquatable<HostId>
    {
        public HostId(string providerId, string value)
        {
            ProviderId = providerId ?? throw new ArgumentNullException(nameof(providerId));
            Value = value ?? throw new ArgumentNullException(nameof(value));
        }

        public string ProviderId { get; }
        public string Value { get; }

        public bool Equals(HostId other) => ProviderId == other.ProviderId && Value == other.Value;
        public override bool Equals(object? obj) => obj is HostId other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(ProviderId, Value);
    }

    public sealed class HostInfo
    {
        public HostInfo(HostId id, string displayName, bool isAvailable)
        {
            Id = id;
            DisplayName = displayName;
            IsAvailable = isAvailable;
        }

        public HostId Id { get; }
        public string DisplayName { get; }
        public bool IsAvailable { get; }
    }
}
