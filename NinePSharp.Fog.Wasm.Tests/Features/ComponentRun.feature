@fog_wasm_component
Feature: A component's core module is linked and its run entry is lifted
  The component layer reads the component, admits its core module, instantiates it and calls the
  exported run. This fixture uses a core module with no imports and a no-argument run; the full
  canonical ABI follows in C3.

  Background:
    Given a kernel that runs WASM applications

  @WASM_COMPONENT_002
  Scenario: A minimal component runs its core module's run entry
    Given "/bin/app" holds the component "component-run"
    When a child with a pipe as descriptor 1 execs "/bin/app"
    Then the parent's wait message for it is empty

  @WASM_COMPONENT_004
  Scenario: A component writes to stdout through the WASI 0.2 interface and the helper
    Given a kernel that runs WASM applications in a helper
    And "/bin/app" holds the component "component-stdout"
    When a child with a pipe as descriptor 1 execs "/bin/app"
    Then the pipe holds "hello"
    And the parent's wait message for it is empty

  @WASM_COMPONENT_005
  Scenario: A component reads its WASI environment and arguments through the helper
    Given a kernel that runs WASM applications in a helper
    And "/bin/app" holds the component "component-env"
    When a child with a pipe as descriptor 1 execs "/bin/app" with the arguments "report daily"
    Then the pipe holds "AEC"
    And the parent's wait message for it is empty

  @WASM_COMPONENT_006
  Scenario: A hostile environment pointer is refused without killing the helper
    Given a kernel that runs WASM applications in a helper
    And "/bin/app" holds the component "component-env-overflow"
    When a child with a pipe as descriptor 1 execs "/bin/app" with the arguments "report daily"
    Then the parent's wait message for it is empty

  @WASM_COMPONENT_007
  Scenario: A component exits through wasi:cli/exit
    Given a kernel that runs WASM applications in a helper
    And "/bin/app" holds the component "component-exit"
    When a child with a pipe as descriptor 1 execs "/bin/app"
    Then the parent's wait message for it is "app <pid>: wasm-exit 3"

  @WASM_COMPONENT_008
  Scenario: A component reads the monotonic clock
    Given a kernel that runs WASM applications in a helper
    And "/bin/app" holds the component "component-clock"
    When a child with a pipe as descriptor 1 execs "/bin/app"
    Then the pipe holds "C"

  @WASM_COMPONENT_009
  Scenario: A component reads bounded random bytes
    Given a kernel that runs WASM applications in a helper
    And "/bin/app" holds the component "component-random"
    When a child with a pipe as descriptor 1 execs "/bin/app"
    Then the pipe holds "R"

  @WASM_COMPONENT_010
  Scenario: An oversized random request is refused and the helper survives
    Given a kernel that runs WASM applications in a helper
    And "/bin/app" holds the component "component-random-oversize"
    When a child with a pipe as descriptor 1 execs "/bin/app"
    Then the pipe holds "x"
    And the parent's wait message for it is empty

  @WASM_COMPONENT_011
  Scenario: A component sees an empty preopens list
    Given a kernel that runs WASM applications in a helper
    And "/bin/app" holds the component "component-preopens"
    When a child with a pipe as descriptor 1 execs "/bin/app"
    Then the pipe holds "P"
    And the parent's wait message for it is empty

  @WASM_COMPONENT_012
  Scenario: A component writes to stderr through the helper
    Given a kernel that runs WASM applications in a helper
    And "/bin/app" holds the component "component-stderr"
    When a child with pipes as descriptors 1 and 2 execs "/bin/app"
    Then the component's wait message is empty
    And the stderr pipe holds "err"

  @WASM_COMPONENT_003
  Scenario: A component links two core modules with separate memories
    Given "/bin/app" holds the linked component "component-link-a" and "component-link-b"
    When a child with a pipe as descriptor 1 execs "/bin/app"
    Then the parent's wait message for it is empty
