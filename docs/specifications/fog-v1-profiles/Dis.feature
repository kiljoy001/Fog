@fog_v1_profiles @dis
Feature: Dis programs run as Fog processes with the kernel as Sys
  A Dis module exec'd in Fog is one process whose Progs reach the Fog kernel directly,
  each through its own Inferno Osenv.

  # Slice 1: exec and init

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
      | is                                                        |
      | starts with c0 0c 80 30 and is truncated after its header |
      | is a module with no init                                  |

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
      | ends                          | status        |
      | returns                       |               |
      | raises "fail:usage"           | usage         |
      | raises "array bounds error"   | array bounds error |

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

  # Slice 2: Sys on the process's environment

  @FOG_DIS_05
  Scenario: Sys reaches the process's own namespace and descriptors
    Given a process whose namespace binds a ramfs on /tmp
    When its Dis program creates /tmp/x, writes "data", and reopens and reads it
    Then it reads "data"
    And a Fog command run in the same namespace reads "data" from /tmp/x

  @FOG_DIS_06
  Scenario: A failing Sys call sets the error string %r formats
    When a Dis program opens /does/not/exist
    Then open returns nil
    And sprint("%r") gives the kernel's error text for that open

  @FOG_DIS_07
  Scenario: A Sys call that waits parks only its own Prog
    Given a Dis program with one Prog reading an empty pipe
    When a second Prog of the same program writes a file and then writes "x" to the pipe
    Then the file is written while the first Prog is still waiting
    And the first Prog reads "x"

  # Slice 3: spawn and per-Prog environments

  @FOG_DIS_08
  Scenario: A spawned Prog shares its parent's environment
    When a Prog binds /a over /b and then spawns a Prog
    Then the spawned Prog sees /a at /b
    And a descriptor either Prog opens afterwards is visible to the other

  @FOG_DIS_09
  Scenario Outline: pctl changes only the calling Prog's environment
    Given a Prog that spawned a sibling before calling pctl(<flag>, nil)
    When the Prog changes its <group>
    Then the sibling's <group> is unchanged
    And other Fog processes see no change

    Examples:
      | flag    | group       |
      | FORKNS  | namespace   |
      | NEWNS   | namespace   |
      | FORKFD  | descriptors |
      | NEWFD   | descriptors |
      | FORKENV | environment |
      | NEWENV  | environment |

  @FOG_DIS_10
  Scenario: NEWFD keeps only the descriptors in movefd
    Given a Prog holding descriptors 0, 1, 2 and 5
    When it calls pctl(NEWFD, 1 :: 5 :: nil)
    Then it holds descriptors 1 and 5 only

  @FOG_DIS_11
  Scenario: Progs are not Fog processes
    When a Dis program spawns three Progs
    Then Fog's process table holds one process for the program
    And each pctl returns a distinct id that no Fog process holds

  # Slice 4: load and FD finalization

  @FOG_DIS_12
  Scenario: load reads a module through the Prog's namespace
    Given a library module bound at /dis/lib/greet.dis in one Prog's namespace only
    When that Prog loads /dis/lib/greet.dis
    Then the load succeeds
    And the same load in a Prog without that binding returns nil

  @FOG_DIS_13
  Scenario: Dropping the last ref FD closes the descriptor
    When a Dis program opens a file and drops every reference to its FD
    Then after the VM collects it the kernel no longer holds that descriptor

  # Slice 7: draw9

  @FOG_DIS_15
  Scenario: A Dis program draws through the draw9 device in its namespace
    Given Fog's draw9 device mounted at /dev in a process's namespace
    When a Dis program opens /dev/draw/new, reads its geometry and writes a batch to /dev/draw/<id>/data
    Then the device's target holds the drawn pixels
    And the program used only Sys open, read and write

  @FOG_DIS_16
  Scenario: Vaultfall runs unchanged in Fog
    Given Vaultfall's .dis modules installed in the namespace and its tables bound at /data
    When rc execs vaultfall with Fog's draw9 device at /dev
    Then the device receives its first frame
    And a key written to /dev/kbd reaches the game

  @FOG_DIS_17
  Scenario: The display follows the namespace
    Given a second machine serving a draw9 device
    When a process binds that machine's /dev/draw over its own and execs a Dis program that draws
    Then the frame appears on the second machine's device and not on the local one

  @FOG_DIS_18
  Scenario: 3D renders on the viewer's GPU, not where the program runs
    Given a Dis program on one machine and a viewer's draw9 device with a GPU target on another
    When the program binds the viewer's /dev/draw and writes scene records to its session's scene file
    Then the viewer's GPU target renders the scene
    And only scene records, not pixels, crossed 9P between the machines

  @FOG_DIS_19
  Scenario Outline: Both GPU targets render the same records the same way
    Given a scene of records written by a Dis program
    When the <target> target renders it
    Then its frame matches the other GPU target's frame within the tolerance the scene spec sets
    And its 2D drawing matches the CPU reference target

    Examples:
      | target |
      | WebGPU |
      | Vulkan |

  @FOG_DIS_20
  Scenario: The viewer holds no application data
    Given a cluster application that draws a chart of a table it reads
    When a viewer shows the application's display
    Then the viewer receives only draw9 commands and scene records
    And none of the table's records reach the viewer

  # Slice 6: kill

  @FOG_DIS_14
  Scenario: Killing the process ends every Prog, parked or running
    Given a Dis program with one Prog parked on a pipe read and one Prog in a loop
    When the Fog process is killed
    Then both Progs end, the parent's Waitmsg reports the kill
    And no descriptor of the program stays open
