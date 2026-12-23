@fog_wasm_component
Feature: A component preamble reaches the component parser
  Preview 2 starts where Preview 1 ends: the loader recognises the component preamble and hands
  the image to the component parser, which owns the profile and version checks. Until that parser
  exists, the loader must not report the same refusal as a malformed core module.

  Background:
    Given a kernel that runs WASM applications

  @WASM_COMPONENT_001
  Scenario: A component preamble is offered to the component parser
    Given "/bin/app" holds the bytes 00 61 73 6d 0d 00 01 00
    When a child with "/tmp/f" open as descriptor 3 execs "/bin/app"
    Then exec fails with "component header invalid"
    And the child still has descriptor 3 open and its own name

  @WASM_COMPONENT_001
  Scenario: A bad version or layer remains an invalid executable
    Given "/bin/app" holds the bytes 00 61 73 6d 0d 00 00 00
    When a child with "/tmp/f" open as descriptor 3 execs "/bin/app"
    Then exec fails with "exec header invalid"
    And the child still has descriptor 3 open and its own name
