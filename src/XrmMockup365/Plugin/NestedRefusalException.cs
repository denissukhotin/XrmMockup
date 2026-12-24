using Microsoft.Xrm.Sdk;
using System;
using System.ServiceModel;

namespace DG.Tools.XrmMockup
{
    /// <summary>
    /// What a plugin gets when a plugin on a request of its own refuses: in Dataverse the refusal crosses the service as
    /// a fault. It keeps the original, which the caller from outside gets when no plugin on the way handles the fault.
    /// </summary>
    internal sealed class NestedRefusalException : FaultException<OrganizationServiceFault>
    {
        // The code of a business process error, which a plugin raises with an InvalidPluginExecutionException.
        private const int IsvAborted = unchecked((int)0x80040265);

        public NestedRefusalException(InvalidPluginExecutionException refusal)
            : base(new OrganizationServiceFault { ErrorCode = IsvAborted, Message = refusal.Message }, new FaultReason(refusal.Message))
        {
            Refusal = refusal;
        }

        public InvalidPluginExecutionException Refusal { get; }
    }
}
