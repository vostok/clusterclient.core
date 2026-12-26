using System;
using JetBrains.Annotations;
using Vostok.Commons.Collections;

namespace Vostok.Clusterclient.Core.Model
{
    public partial class Headers
    {
        /// <summary>
        /// Builds headers incrementally while preserving all snapshots returned by
        /// <see cref="Build"/>. Instances of this class are not thread-safe.
        /// </summary>
        [PublicAPI]
        public sealed class Builder
        {
            private readonly int capacity;
            private ImmutableArrayDictionary<string, string> properties;
            private Headers snapshot;
            private bool shared;

            /// <summary>
            /// Creates an empty builder. Storage is allocated on the first write.
            /// </summary>
            /// <param name="capacity">Initial capacity; zero selects automatic growth.</param>
            public Builder(int capacity = 0)
            {
                if (capacity < 0)
                    throw new ArgumentOutOfRangeException(nameof(capacity));
                this.capacity = capacity;
            }

            internal Builder(Headers source)
            {
                snapshot = source;
                properties = source.headers;
                shared = true;
            }

            /// <summary>Returns the number of headers currently in the builder.</summary>
            public int Count => properties?.Count ?? 0;

            /// <summary>Returns the current value, or null when the name is absent.</summary>
            [CanBeNull]
            public string this[string name] => properties != null && properties.TryGetValue(name, out var value) ? value : null;

            /// <summary>
            /// Sets a header, comparing names without regard to case. Equal values leave
            /// the existing name and value unchanged, as with <see cref="Headers.Set(string,string)"/>.
            /// </summary>
            [NotNull]
            public Builder Set([NotNull] string name, [NotNull] string value)
            {
                var target = properties ?? new ImmutableArrayDictionary<string, string>(capacity == 0 ? 4 : capacity, StringComparer.OrdinalIgnoreCase);
                properties = target.SetUnsafe(name, value, true, ref shared);
                return this;
            }

            /// <summary>Sets a header using the value's string representation.</summary>
            [NotNull]
            public Builder Set<T>([NotNull] string name, [NotNull] T value) => Set(name, value.ToString());

            /// <summary>
            /// Returns an immutable snapshot. Without effective changes, returns the
            /// previous snapshot (or the source headers supplied to ToBuilder).
            /// Further builder writes preserve every returned snapshot.
            /// </summary>
            [NotNull]
            public Headers Build()
            {
                if (properties == null)
                    return Empty;
                if (snapshot != null && ReferenceEquals(properties, snapshot.headers))
                    return snapshot;

                shared = true;
                return snapshot = new Headers(properties);
            }
        }
    }
}
