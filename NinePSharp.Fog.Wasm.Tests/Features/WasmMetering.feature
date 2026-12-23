@fog_wasm_metering
Feature: A WASI application's host calls and bytes are metered
  Each host call consumes one p_host_calls unit, invalid calls included, and a validated call
  charges its requested buffer capacity against p_io_bytes before the IO. Counters never reset.
  Exhausting either ends the process with host-call-limit or io-limit, and a zero exit cannot
  hide it.

  @WASM_METER_001
  Scenario Outline: The host-call limit is the number of calls, and the eleventh ends the process
    Given a kernel that runs WASM applications with a host-call limit of <calls> and an IO limit of 1000
    And "/bin/report" holds the application "many-calls"
    When a child with a pipe as descriptor 1 execs "/bin/report"
    Then the parent's wait message for it is "<message>"

    Examples:
      | calls | message                        |
      | 10    | report <pid>: host-call-limit  |
      | 12    |                                |

  @WASM_METER_001
  Scenario Outline: An invalid call counts against the host-call limit
    Given a kernel that runs WASM applications with a host-call limit of <calls> and an IO limit of 1000
    And "/bin/report" holds the application "bad-calls"
    When a child with a pipe as descriptor 1 execs "/bin/report"
    Then the parent's wait message for it is "<message>"

    Examples:
      | calls | message                        |
      | 10    | report <pid>: host-call-limit  |
      | 12    | report <pid>: wasm-exit 8      |

  @WASM_METER_002
  Scenario Outline: The IO limit is charged before the kernel call
    Given a kernel that runs WASM applications with a host-call limit of 100 and an IO limit of <bytes>
    And "/bin/report" holds the application "write-two"
    When a child with a pipe as descriptor 1 execs "/bin/report"
    Then the parent's wait message for it is "<message>"

    Examples:
      | bytes | message                     |
      | 100   | report <pid>: io-limit      |
      | 200   |                             |
