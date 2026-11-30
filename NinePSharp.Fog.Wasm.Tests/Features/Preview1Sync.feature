@fog_wasm_preview1
Feature: A WASI application syncs what it wrote where its file server can promise durability
  fd_sync and fd_datasync commit what the descriptor wrote on a file server that can promise it,
  as gefs does, and fail NOTSUP on one that cannot, as ramfs cannot. A descriptor not open for
  writing has nothing to commit, so syncing it succeeds without a provider call. The rights
  FD_SYNC and FD_DATASYNC are required before either call reaches the provider.

  @WASI_NS_027
  Scenario: fd_sync commits on gefs and the bytes are there after the store is opened again
    Given a kernel on a gefs store that runs WASM applications
    And "/bin/report" holds the application "sync"
    When a child with "/tmp" open for reading as descriptor 3 and a pipe as descriptor 1 execs "/bin/report"
    Then the parent's wait message for it is empty
    When the store is closed and opened again
    Then the reopened store's "/tmp/out" holds "kept"

  @WASI_NS_027
  Scenario: fd_datasync commits on gefs too
    Given a kernel on a gefs store that runs WASM applications
    And "/bin/report" holds the application "datasync"
    When a child with "/tmp" open for reading as descriptor 3 and a pipe as descriptor 1 execs "/bin/report"
    Then the parent's wait message for it is empty
    When the store is closed and opened again
    Then the reopened store's "/tmp/out" holds "kept"

  @WASI_NS_027
  Scenario: A descriptor not open for writing has nothing to commit
    Given a kernel that runs WASM applications
    And "/bin/report" holds the application "sync-readonly"
    When a child with "/tmp" open for reading as descriptor 3 and a pipe as descriptor 1 execs "/bin/report"
    Then the parent's wait message for it is empty

  @WASI_NS_013
  Scenario: fd_sync without FD_SYNC is NOTCAPABLE before the file server is asked
    Given a kernel that runs WASM applications
    And "/bin/report" holds the application "sync-no-right"
    When a child with "/tmp" open for reading as descriptor 3 and a pipe as descriptor 1 execs "/bin/report"
    Then the parent's wait message for it is "report <pid>: wasm-exit 76"

  @WASI_NS_013
  Scenario Outline: A file server without a durability guarantee is NOTSUP
    Given a kernel that runs WASM applications
    And "/bin/report" holds the application "<fixture>"
    When a child with "/tmp" open for reading as descriptor 3 and a pipe as descriptor 1 execs "/bin/report"
    Then the parent's wait message for it is "report <pid>: wasm-exit 58"

    Examples:
      | fixture  |
      | sync     |
      | datasync |
