using JetBrains.Annotations;

namespace Vostok.Clusterclient.Core.Model
{
    [PublicAPI]
    public static class ClusterResultExtensions
    {
        /// <summary>
        /// Replaces the selected response and the matching replica's response without changing the original result.
        /// A response supplied by a custom selector may have no matching replica.
        /// </summary>
        [Pure]
        [NotNull]
        public static ClusterResult WithSelectedResponse([NotNull] this ClusterResult result, [NotNull] Response response) =>
            ReferenceEquals(result.Response, response) ? result : new ClusterResult(result, response);
    }
}
