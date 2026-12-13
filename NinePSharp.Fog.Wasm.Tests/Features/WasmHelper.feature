@fog_wasm_helper
Feature: A WASM application runs in one OS helper process over private 9P
  The virtual process owns the namespace, descriptors and rights; the helper has no host path to
  them. The helper reads its spec, runs the module with WASI over the private 9P channel, and the
  parent sees an ordinary Waitmsg.

  Background:
    Given a kernel that runs WASM applications in a helper

  @WASM_HELPER_001
  Scenario: A hello application runs in the helper
    Given "/bin/hello" holds the application "hello"
    When a child with a pipe as descriptor 1 execs "/bin/hello"
    Then the pipe holds "hello"
    And the parent's wait message for it is empty

  @WASM_HELPER_002
  Scenario: The helper receives the argv exec was given
    Given "/bin/report" holds the application "echo-args"
    When a child with a pipe as descriptor 1 execs "/bin/report" with the arguments "report daily"
    Then the pipe holds "report\ndaily\n"
    And the parent's wait message for it is empty

  @WASM_HELPER_002
  Scenario: The helper receives the process's environment
    Given "/bin/report" holds the application "environ"
    And the process's environment holds "region" as "north"
    When a child with a pipe as descriptor 1 execs "/bin/report"
    Then the pipe holds "timezone=GMT 0 GMT 0\n0\n\n\nregion=north\n"
    And the parent's wait message for it is empty

  @WASM_HELPER_003
  Scenario: The helper reads through a preopen and writes through descriptor 1
    Given "/bin/report" holds the application "helper-read"
    And "/tmp/report" holds "daily"
    When a child with "/tmp" open for reading as descriptor 3 and a pipe as descriptor 1 execs "/bin/report"
    Then the pipe holds "daily"
    And the parent's wait message for it is empty
