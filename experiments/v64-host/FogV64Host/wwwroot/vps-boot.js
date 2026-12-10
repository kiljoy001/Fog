// Boot settings for the v64 VPS page.
//
// No relay means no network: do not attach a NIC, and pass nonet so the
// guest skips the /net/cs and /net/dns wait.  wisp://browser is not a
// network because a browser cannot open raw connections.  A real relay
// URL keeps the virtio NIC and lets the guest's net.rc publish netstate.
export function bootConfig(relay) {
  const noNetwork = !relay || relay === 'none' || relay === 'browser' ||
    relay === 'wisp://browser';
  return {
    noNetwork,
    cmdline: `bootargs=local!#9/0 nobootprompt=local gefsroot=1${noNetwork ? ' nonet=1' : ''}`,
    netDevice: noNetwork ? { type: 'none' } : { type: 'virtio', relay_url: relay },
  };
}
