using System;
using System.Threading.Tasks;
using JetBrains.Annotations;
using Vostok.Clusterclient.Core.Model;

namespace Vostok.Clusterclient.Core.Modules
{
    internal class AuxiliaryHeadersModule : IRequestModule
    {
        private readonly string priorityHeader;
        private readonly string identityHeader;

        public AuxiliaryHeadersModule(
            [NotNull] string priorityHeader = HeaderNames.RequestPriority, 
            [NotNull] string identityHeader = HeaderNames.ApplicationIdentity)
        {
            this.priorityHeader = priorityHeader ?? throw new ArgumentNullException(nameof(priorityHeader));
            this.identityHeader = identityHeader ?? throw new ArgumentNullException(nameof(identityHeader));
        }

        public Task<ClusterResult> ExecuteAsync(IRequestContext context, Func<IRequestContext, Task<ClusterResult>> next)
        {
            var request = context.Request;
            var headers = request.Headers;

            var priority = context.Parameters.Priority;
            if (priority.HasValue)
                headers = (headers ?? Headers.Empty).Set(priorityHeader, priority.Value);

            var applicationName = context.ClientApplicationName;
            if (!string.IsNullOrEmpty(applicationName) && headers?[identityHeader] == null)
                headers = (headers ?? Headers.Empty).Set(identityHeader, applicationName);

            if (!ReferenceEquals(headers, request.Headers))
                context.Request = request.WithHeaders(headers);

            return next(context);
        }
    }
}