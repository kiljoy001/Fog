@fog_wasm_exec
Feature: Exec recognises a WASM file by its whole preamble
  A core module begins 00 61 73 6d 01 00 00 00 and runs with WASI Preview 1. A component
  begins 00 61 73 6d 0d 00 01 00 and, until the component layer lands, is refused. Any other
  version or layer after the magic is refused as "exec header invalid", and the process keeps
  its image, its descriptors and its name. A file that does not begin with the WASM magic is
  not offered to the WASM loader at all and fails exec as any other unknown format does.

  Background:
    Given a kernel that runs WASM applications

  @WASM_CM_001
  Scenario: A core module is recognised by its eight-byte preamble and runs
    Given "/bin/hello" holds the application "hello"
    When a child with a pipe as descriptor 1 execs "/bin/hello"
    Then the pipe holds "hello"
    And the parent's wait message for it is empty

  @WASM_CM_001
  Scenario: A component preamble is refused by the component parser until the layer runs it
    Given "/bin/app" holds the bytes 00 61 73 6d 0d 00 01 00
    When a child with "/tmp/f" open as descriptor 3 execs "/bin/app"
    Then exec fails with "component header invalid"
    And the child still has descriptor 3 open and its own name

  @WASM_CM_001
  Scenario Outline: Any other version or layer after the magic is refused
    Given "/bin/app" holds the bytes <bytes>
    When a child with "/tmp/f" open as descriptor 3 execs "/bin/app"
    Then exec fails with "exec header invalid"
    And the child still has descriptor 3 open and its own name

    Examples:
      | bytes                       | what                         |
      | 00 61 73 6d 02 00 00 00     | another core version         |
      | 00 61 73 6d 0d 00 00 00     | a component with layer 0.0   |
      | 00 61 73 6d 0d 00 01 01     | a component with layer 1.1   |
      | 00 61 73 6d 01 00          | a header cut inside the preamble |

  @WASM_CM_001
  Scenario: A file without the WASM magic is not a WASM application
    Given "/bin/app" holds "not wasm"
    When a child with "/tmp/f" open as descriptor 3 execs "/bin/app"
    Then exec fails with "exec header invalid"
    And the child still has descriptor 3 open and its own name
