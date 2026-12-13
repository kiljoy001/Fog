// Fast boot: the VPS page must not attach a NIC or wait for network
// services when it has no usable relay.
import assert from 'node:assert/strict';
import { bootConfig } from '../FogV64Host/wwwroot/vps-boot.js';

const noNetwork = [undefined, null, '', 'none', 'browser', 'wisp://browser'];
for (const relay of noNetwork) {
  const boot = bootConfig(relay);
  assert.equal(boot.netDevice.type, 'none', `relay ${JSON.stringify(relay)} must not attach a NIC`);
  assert.match(boot.cmdline, / nonet=1$/, `relay ${JSON.stringify(relay)} must append nonet`);
  assert.equal(boot.noNetwork, true, `relay ${JSON.stringify(relay)} must be no network`);
}

for (const relay of ['wisp://example/ws', 'ws://127.0.0.1:9/relay']) {
  const boot = bootConfig(relay);
  assert.equal(boot.noNetwork, false, `relay ${relay} must keep the NIC`);
  assert.deepEqual(boot.netDevice, { type: 'virtio', relay_url: relay });
  assert.ok(!boot.cmdline.includes('nonet'), `relay ${relay} must not pass nonet`);
  assert.match(boot.cmdline, /gefsroot=1$/);
}

console.log('VPS-BOOT-CONFIG PASS');
