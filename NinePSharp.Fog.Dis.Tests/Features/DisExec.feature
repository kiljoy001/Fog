@fog_dis_exec
Feature: Exec runs a Dis module's init as a Fog process
  docs/specifications/fog-v1-profiles/Dis.md, slice 1. A 64-bit Dis module, plain or signed, is
  recognised by its magic word; its init runs with exec's argv and a nil context, with $Sys on the
  process's own descriptors, and its end becomes the process's status as Inferno's sh reads it.

  Background:
    Given a kernel that runs Dis modules

  @FOG_DIS_01
  Scenario Outline: Exec recognises a Dis module by its magic word
    Given a module whose first bytes are <bytes> installed at /bin/hello
    When a process execs /bin/hello with argv "hello world"
    Then exec loads it as Dis and calls its init with argv "hello world"

    Examples:
      | bytes       |
      | c0 0c 80 30 |
      | c0 0e 17 22 |

  @FOG_DIS_02
  Scenario Outline: A Dis module exec cannot load leaves the process unchanged
    Given a file at /bin/broken that <is>
    When a process with "/tmp/f" open as descriptor 3 and /tmp bound on /usr execs /bin/broken
    Then exec fails with "exec header invalid"
    And the process still has descriptor 3 open, /tmp bound on /usr and its own name

    Examples:
      | is                                                |
      | starts with c0 0c 80 30 and is truncated after its header |
      | is a module with no init                          |

  @FOG_DIS_03
  Scenario: Inferno's echo and cat run under rc
    Given purgatorio's echo.dis and cat.dis installed at /bin/echo and /bin/cat
    When rc runs "echo hello | cat; echo $status"
    Then rc's standard output is "hello\n\n"

  @FOG_DIS_04
  Scenario Outline: A Dis process's exit status follows Inferno's fail convention
    Given a Dis command whose init <ends>
    When its parent waits for it
    Then the Waitmsg status is "<status>"

    Examples:
      | ends                        | status             |
      | returns                     |                    |
      | raises "fail:usage"         | usage              |
      | raises "array bounds error" | array bounds error |

  @FOG_DIS_21
  Scenario: Slice 1's Sys functions meet Inferno's edge cases
    Given "/tmp/data" holds "abcdefgh" and sysedge.dis is installed at /bin/sysedge
    When a process execs /bin/sysedge with argv "sysedge"
    Then it prints, with the kernel's own error texts
      """
      fildes nil: <bad fd>
      open nil: <no such file>
      read nil fd -1: <bad fd>
      open nil path: <empty path>
      read nil fd none -1: <bad fd>
      write nil fd -1
      write nil fd none -1
      fprint nil fd -1
      read long 4
      buf abcd
      read negative 0
      read nil buf 0
      read slice 2
      buf abef
      reopen nil 1
      refildes nil 1
      write negative 0
      write nil buf 0
      be write long 2
      f-7 fprint 3

      """

  @FOG_DIS_22
  Scenario: The process ends with its last Prog
    Given spawn.dis installed at /bin/spawn, whose init returns before the Prog it spawned prints
    When a process execs /bin/spawn with argv "spawn"
    Then it prints, with the kernel's own error texts
      """
      spawned

      """

  @FOG_DIS_23
  Scenario: The VM's own modules load beside Fog's Sys
    Given natives.dis installed at /bin/natives
    When a process execs /bin/natives with argv "natives"
    Then it prints, with the kernel's own error texts
      """
      1 1 1 1
      4

      """
