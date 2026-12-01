@fog_wasm_reap
Feature: REAP ends the virtual process and its helper immediately
  A spinning guest has no import at which to notice a note. REAP marks the virtual process
  reaped, fences its imports, kills the helper and gives the parent the kill Waitmsg.

  Background:
    Given a kernel that runs WASM applications in a helper

  @WASM_REAP_001
  Scenario: A spinning guest is reaped and its proc entry disappears
    Given "/bin/report" holds the application "spin-ready"
    When the parent starts a spinning child and reaps it
    Then the reap wait message for it is "report <pid>: kill"
    And the reaped child has no proc entry

  @WASM_REAP_001
  Scenario: The kill note reaps a spinning guest too
    Given "/bin/report" holds the application "spin-ready"
    When the parent posts kill to the spinning child and waits
    Then the reap wait message for it is "report <pid>: kill"
    And the reaped child has no proc entry

  @WASM_REAP_002
  Scenario: Reaping the helper clunks an ORCLOSE descriptor
    Given "/bin/report" holds the application "spin-ready"
    And "/tmp/scratch" holds ""
    When the parent starts a spinning child holding "/tmp/scratch" ORCLOSE as descriptor 3 and reaps it
    Then the reap wait message for it is "report <pid>: kill"
    And the file "/tmp/scratch" is gone

  @WASM_REAP_003
  Scenario: Reap closes the helper's stdout and the pipe sees end of file
    Given "/bin/report" holds the application "spin-ready"
    When the parent starts a spinning child and reaps it while its stdout stays open
    Then the reap wait message for it is "report <pid>: kill"

  @WASM_REAP_005
  Scenario: A spinning child stays running until it is reaped
    Given "/bin/report" holds the application "spin-ready"
    When the parent starts a spinning child and leaves it running
    Then the reap wait message for it is "report <pid>: kill"
