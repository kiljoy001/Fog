using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NinePSharp.Client;
using NinePSharp.Constants;
using NinePSharp.Messages;

namespace NinePSharp.Fog.Membership;

/// <summary>
/// Where a membership table's two slot files live: a directory of the host, or a directory of the
/// cluster's data node reached over 9P. A slot is read whole and written whole.
/// </summary>
public interface IFogMembershipSlots
{
    /// <summary>The slot's bytes, or null when it does not exist yet.</summary>
    Task<byte[]?> ReadAsync(string slot, CancellationToken cancellationToken);

    /// <summary>Replaces the slot's bytes, creating it if it does not exist, and makes them durable.</summary>
    Task WriteAsync(string slot, byte[] bytes, CancellationToken cancellationToken);
}
