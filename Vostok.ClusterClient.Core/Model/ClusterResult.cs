using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using JetBrains.Annotations;

namespace Vostok.Clusterclient.Core.Model
{
    /// <summary>
    /// Represent the final result of sending request to a cluster of replicas.
    /// </summary>
    // ReSharper disable once InheritdocConsiderUsage
    [PublicAPI]
    public class ClusterResult : IDisposable
    {
        private readonly Response selectedResponse;
        private readonly int transformedReplicaIndex = -1;

        /// <param name="status">Result status.</param>
        /// <param name="replicaResults">The results of replica requests made during request execution.</param>
        /// <param name="selectedResponse">The final selected response.</param>
        /// <param name="request">A request which has been sent with this result.</param>
        [PublicAPI]
        public ClusterResult(
            ClusterResultStatus status,
            [NotNull] IList<ReplicaResult> replicaResults,
            [CanBeNull] Response selectedResponse,
            [NotNull] Request request)
        {
            this.selectedResponse = selectedResponse;

            Status = status;
            Request = request;
            ReplicaResults = replicaResults;
        }

        internal ClusterResult(ClusterResult source, Response response)
            : this(source.Status, source.ReplicaResults, response, source.Request)
        {
            RetainedStreams = source.RetainedStreams;
            if (source.selectedResponse == null || response == null)
                return;

            transformedReplicaIndex = source.FindSelectedReplicaIndex();
            if (transformedReplicaIndex < 0)
                return;

            var results = source.ReplicaResults.ToArray();
            var original = results[transformedReplicaIndex];
            results[transformedReplicaIndex] = new ReplicaResult(original.Replica, response, original.Verdict, original.Time);
            ReplicaResults = results;

            // A new stream may wrap the old one. Keep the latter alive until the caller disposes the result.
            if (response.HasStream && RetainedStreams.Length > 0)
                RetainedStreams = RetainedStreams.Where(stream => !ReferenceEquals(stream, response.Stream)).ToArray();
            if (original.Response.HasStream && !ReferenceEquals(original.Response.Stream, response.Stream))
                RetainedStreams = new[] {original.Response.Stream}.Concat(RetainedStreams).ToArray();
        }

        internal Stream[] RetainedStreams { get; } = Array.Empty<Stream>();

        /// <summary>
        /// Returns result status. <see cref="ClusterResultStatus.Success"/> value indicates that everything's good.
        /// </summary>
        public ClusterResultStatus Status { get; }

        /// <summary>
        /// <para>Returns the results of replica requests made during request execution.</para>
        /// <para>
        /// Returned list may contain results whose responses have <see cref="ResponseCode.Unknown"/> code.
        /// This usually indicates that request execution has stopped before receiving responses from these replicas.
        /// This can occur when using a <see cref="Strategies.ParallelRequestStrategy"/> or <see cref="Strategies.ForkingRequestStrategy"/>.
        /// </para>
        /// </summary>
        [NotNull]
        public IList<ReplicaResult> ReplicaResults { get; }

        /// <summary>
        /// <para>Returns the final selected response.</para>
        /// <para>By default this property returns a response selected by <see cref="Misc.IResponseSelector"/> implementation.</para>
        /// <para>If no response was received or explicitly selected, this property returns a generated response:</para>
        /// <list type="bullet">
        /// <item><description><see cref="ClusterResultStatus.TimeExpired"/> --> <see cref="ResponseCode.RequestTimeout"/></description></item>
        /// <item><description><see cref="ClusterResultStatus.UnexpectedException"/> --> <see cref="ResponseCode.UnknownFailure"/></description></item>
        /// <item><description>any other status --> <see cref="ResponseCode.Unknown"/></description></item>
        /// </list>
        /// </summary>
        [NotNull]
        public Response Response => selectedResponse ?? GetResponseByStatus();

        /// <summary>
        /// <para>Returns the address of replica which returned final selected <see cref="Response"/>.</para>
        /// <para>May return <c>null</c> if such replica cannot be chosen.</para>
        /// </summary>
        [CanBeNull]
        public Uri Replica => GetFinalReplica();

        /// <summary>
        /// Returns a request which has been sent with this result.
        /// </summary>
        [NotNull]
        public Request Request { get; }

        /// <summary>
        /// Disposes all response streams which linked with this <see cref="ClusterResult"/>.
        /// </summary>
        public void Dispose()
        {
            selectedResponse?.Dispose();

            foreach (var replicaResult in ReplicaResults)
                if (!ReferenceEquals(replicaResult.Response, selectedResponse))
                    replicaResult.Response.Dispose();

            foreach (var stream in RetainedStreams)
                stream.Dispose();
        }

        internal static ClusterResult TimeExpired(Request request)
        {
            return new ClusterResult(ClusterResultStatus.TimeExpired, new ReplicaResult[] {}, null, request);
        }

        internal static ClusterResult ReplicasNotFound(Request request)
        {
            return new ClusterResult(ClusterResultStatus.ReplicasNotFound, new ReplicaResult[] {}, null, request);
        }

        internal static ClusterResult IncorrectArguments(Request request)
        {
            return new ClusterResult(ClusterResultStatus.IncorrectArguments, new ReplicaResult[] {}, null, request);
        }

        internal static ClusterResult UnexpectedException(Request request)
        {
            return new ClusterResult(ClusterResultStatus.UnexpectedException, new ReplicaResult[] {}, null, request);
        }

        internal static ClusterResult Canceled(Request request)
        {
            return new ClusterResult(ClusterResultStatus.Canceled, new ReplicaResult[] {}, null, request);
        }

        internal static ClusterResult Throttled(Request request)
        {
            return new ClusterResult(ClusterResultStatus.Throttled, new ReplicaResult[] {}, null, request);
        }

        private Response GetResponseByStatus()
        {
            switch (Status)
            {
                case ClusterResultStatus.TimeExpired:
                    return Responses.Timeout;

                case ClusterResultStatus.UnexpectedException:
                    return Responses.UnknownFailure;

                case ClusterResultStatus.Canceled:
                    return Responses.Canceled;

                case ClusterResultStatus.Throttled:
                    return Responses.Throttled;

                default:
                    return Responses.Unknown;
            }
        }

        private int FindSelectedReplicaIndex()
        {
            var response = Response;
            // A transform can return a cached response also used by an earlier attempt.
            if (transformedReplicaIndex >= 0 && transformedReplicaIndex < ReplicaResults.Count &&
                ReferenceEquals(ReplicaResults[transformedReplicaIndex].Response, response))
                return transformedReplicaIndex;

            for (var i = 0; i < ReplicaResults.Count; i++)
                if (ReferenceEquals(ReplicaResults[i].Response, response))
                    return i;

            return -1;
        }

        private Uri GetFinalReplica()
        {
            if (ReplicaResults.Count == 0)
                return null;

            var index = FindSelectedReplicaIndex();
            if (index >= 0)
                return ReplicaResults[index].Replica;

            var finalResponse = Response;
            var matchingByResponseCode = ReplicaResults.Where(r => r.Response.Code == finalResponse.Code);
            if (matchingByResponseCode.Count() != 1)
                return null;

            return matchingByResponseCode.Single().Replica;
        }
    }
}