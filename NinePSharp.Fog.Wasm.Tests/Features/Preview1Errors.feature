@fog_wasm_preview1
Feature: Kernel errors reach a WASI application as Preview 1 errnos
  The bridge maps the kernel's error strings once, for both previews. A directory that forbids
  creation is ROFS, a full file system is NOSPC, and an error it does not name is IO.

  Background:
    Given a kernel that runs WASM applications

  @WASI_NS_022
  Scenario: A directory that forbids creation is ROFS
    Given "/bin/report" holds the application "error-rofs"
    When a child with "/" open for reading as descriptor 3 and a pipe as descriptor 1 execs "/bin/report"
    Then the parent's wait message for it is "report <pid>: wasm-exit 69"
