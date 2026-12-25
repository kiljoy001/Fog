using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NinePSharp.Client;
using NinePSharp.Constants;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Membership;

/// <summary>Slots beside a lock file that one holder at a time may open.</summary>
public interface IFogMembershipLockedSlots : IFogMembershipSlots
{
    /// <summary>Takes the table's lock, or returns null when another holder has it; disposing lets it go.</summary>
    Task<IAsyncDisposable?> TryLockAsync(CancellationToken cancellationToken);
}
