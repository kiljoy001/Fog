// Boot settings for the v64 VPS page.
//
// Current behaviour before the fast-boot change: always attach the virtio
// NIC and never pass nonet.  The relay argument is read by the page but
// not used yet.
export function bootConfig(relay) {
  void relay;
  return {
    noNetwork: false,
    cmdline: 'bootargs=local!#9/0 nobootprompt=local gefsroot=1',
    netDevice: { type: 'virtio' },
  };
}
