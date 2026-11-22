#nullable enable
using System;

namespace NeuroGrid.Core
{
    public enum ProviderStatus
    {
        Success,
        NotFound,
        AccessDenied,
        HostUnavailable,
        NoParent,
        Cancelled,
        IoError
    }

    public sealed class ProviderResult<T> where T : class
    {
        private ProviderResult(ProviderStatus status, T? value)
        {
            Status = status;
            Value = value;
        }

        public ProviderStatus Status { get; }
        public T? Value { get; }

        public static ProviderResult<T> Success(T value) =>
            new ProviderResult<T>(ProviderStatus.Success, value ?? throw new ArgumentNullException(nameof(value)));

        public static ProviderResult<T> Failure(ProviderStatus status)
        {
            if (status == ProviderStatus.Success)
                throw new ArgumentException("A successful result requires a value.", nameof(status));

            return new ProviderResult<T>(status, null);
        }
    }
}
