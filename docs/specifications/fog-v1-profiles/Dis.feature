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
  Scenario Outline: Sys reaches the process's own namespace and descriptors
    Given the <bits>-bit fixture "sysnamespace.b" installed at /bin/sysnamespace
    When a process execs /bin/sysnamespace with argv "sysnamespace"
    Then it prints "data\n"
    And a Fog command in the same namespace reads "data" from /tmp/x

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_06
  Scenario Outline: A failing Sys call sets the error string %r formats
    Given the <bits>-bit fixture "syserror.b" installed at /bin/syserror
    When a Dis program opens /does/not/exist
    Then sprint("%r") gives the kernel's error text for that open

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_07
  Scenario Outline: A Sys call that waits parks only its own Prog
    Given the <bits>-bit fixture "syspark.b" installed at /bin/syspark
    When a process execs /bin/syspark with argv "syspark"
    Then it prints "written\nread x\n"
    And "/tmp/park" holds "data"

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_24
  Scenario Outline: Slice 2's Sys functions meet inferno.c's edge cases
    Given the <bits>-bit fixture "sysedge2.b" installed at /bin/sysedge2
    And "/tmp/data" holds "abcdefgh"
    When a process execs /bin/sysedge2 with argv "sysedge2"
    Then it prints, with the kernel's own error texts
      """
      create nil: <empty path>
      seek nil -1: <bad fd>
      readn nil fd -1: <bad fd>
      readn nil fd none 0: stale
      pread nil fd none -1: <bad fd>
      pwrite nil fd none -1: <bad fd>
      readn nil buf 0
      readn negative 0
      readn long 4
      pread nil fd -1: <bad fd>
      pread nil buf 0
      pread negative 0
      pread long 4
      pwrite nil fd -1: <bad fd>
      pwrite nil buf 0
      pwrite negative 0
      pwrite long 4
      dup nil -1: <bad fd>
      fd2path nil 1: <bad fd>
      iounit nil 0: <bad fd>
      pipe short -1
      pipe nil -1
      stat nil -1 0: <empty path>
      stat missing -1 0: <no such file>
      fstat nil -1 0: <bad fd>
      wstat nil -1: <empty path>
      fwstat nil -1: <bad fd>
      dirread nil -1: <bad fd>
      dirread file -1: bad directory format
      dirread short -1: bad directory format
      remove nil -1: <empty path>
      chdir nil -1: <empty path>
      bind nil -1: <empty path>
      bind old nil -1: <empty path>
      mount nil -1: <bad fd>
      unmount nil -1: <empty path>
      unmount old nil -1: <empty path>
      fauth nil 1: <bad fd>
      fversion -1 1: not supported
      sleep none 0
      sleep negative 0
      millisec nonneg 1

      """

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_25
  Scenario Outline: create, seek, readn, pread and pwrite read and write at the offsets asked
    Given the <bits>-bit fixture "sysfile.b" installed at /bin/sysfile
    When a process execs /bin/sysfile with argv "sysfile"
    Then it prints, with the kernel's own error texts
      """
      create 1
      write 8
      seek 2
      read 4 cdef
      readn 3 bcd
      pread 2 ef
      pwrite 2
      after pwrite 2 ef
      same 2 cd cd
      readn eof 8
      seek end 8
      seek neg -1: negative i/o offset

      """

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_26
  Scenario Outline: stat, fstat, wstat, fwstat and dirread carry Dir's fields
    Given the <bits>-bit fixture "sysmeta.b" installed at /bin/sysmeta
    And "/tmp/f" holds "hello" with mode 8r644
    When a process execs /bin/sysmeta with argv "sysmeta"
    Then it prints, with the kernel's own error texts
      """
      fstat 0 f 5 420 0
      stat 0 f 5 420
      stat dir 0 1 128
      stat loop 0 5
      stat loop -1 0
      stat loop 0 5
      fstat loop -1 0
      fstat loop 0 5
      fstat loop -1 0
      wstat 0
      renamed 0
      fwstat 0
      mode 384
      dirread 2
      entry a 1
      entry b 2
      dirread end 0 1
      many first ok 1
      many total 40
      stat missing -1 0: <no such file>
      fstat nil -1 0: <bad fd>

      """

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_27
  Scenario Outline: remove, chdir, fd2path and dup act on the process's namespace and descriptors
    Given the <bits>-bit fixture "sysns.b" installed at /bin/sysns
    When a process execs /bin/sysns with argv "sysns"
    Then it prints, with the kernel's own error texts
      """
      remove 0
      removed 1
      remove missing -1: <no such file>
      chdir 0
      relative 4 data
      chdir missing -1: <no such file>
      fd2path /tmp/d/x
      dup 7
      dup read 0
      dup data 4 data
      fd2path nil 1: <bad fd>

      """

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_28
  Scenario Outline: fauth, mount and unmount use the process's mount driver
    Given the <bits>-bit fixture "sysmount.b" installed at /bin/sysmount
    And a 9P file server whose tree holds "notes" with "hello"
    And the server gives opens an iounit of 4096
    And the server authenticates
    And the process has the client end of a 9P connection as descriptor 3
    When a process execs /bin/sysmount with argv "sysmount"
    Then it prints, with the kernel's own error texts
      """
      fauth 1
      auth read 6 proof?
      auth write 6
      mount 0
      iounit 4096
      read 5 hello
      unmount 0
      gone 1
      unmount missing -1: not mounted

      """
    And the server was asked to authenticate "glenda" for ""
    And the server was asked to attach "glenda" for ""

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_29
  Scenario Outline: bind, unmount, pipe, werrstr and iounit meet their sys.m signatures
    Given the <bits>-bit fixture "sysdesc.b" installed at /bin/sysdesc
    When a process execs /bin/sysdesc with argv "sysdesc"
    Then it prints, with the kernel's own error texts
      """
      bind 0
      bound 5 bound
      unmount 0
      unbound 1
      bind b 0
      bind c 0
      union 1 c
      named unmount 0
      after named 1 b
      unmount all 0
      pipe 0 1 1
      pipe write 1
      pipe read 1 y
      pipe short -1
      werrstr 0
      err custom
      werrstr nil 0
      err nil error
      iounit nil 0: <bad fd>

      """

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_30
  Scenario Outline: sleep waits on the kernel's clock and millisec reads it
    Given the <bits>-bit fixture "systime.b" installed at /bin/systime
    When a process execs /bin/systime with argv "systime"
    Then it prints "millisec nonneg 1\nsleep none 0\nsleep negative 0\nsleep 30 0\nelapsed 1\nmillisec back 1\n"

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_31
  Scenario Outline: fversion fails with an error until a later slice
    Given the <bits>-bit fixture "sysversion.b" installed at /bin/sysversion
    When a process execs /bin/sysversion with argv "sysversion"
    Then it prints "fversion -1 1: not supported\n"

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_32
  Scenario Outline: readn keeps what it read before a later read fails
    Given the <bits>-bit fixture "sysreadn.b" installed at /bin/sysreadn
    And a 9P file server whose tree holds "notes" with "hello"
    And the server's tree holds "slow" with "hello"
    And the server reads at most 2 bytes and refuses its second read of "slow"
    And the process has the client end of a 9P connection as descriptor 3
    When a process execs /bin/sysreadn with argv "sysreadn"
    Then it prints, with the kernel's own error texts
      """
      mount nil old -1: <empty path>
      mount 0
      readn 2: server read error

      """

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_33
  Scenario Outline: readn asks only for the bytes left of its count
    Given the <bits>-bit fixture "sysreadnpipe.b" installed at /bin/sysreadnpipe
    When a process execs /bin/sysreadnpipe with argv "sysreadnpipe"
    Then it prints "readn 4 abcd\n"

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_34
  Scenario Outline: a Sys result goes into the variable it already holds
    Given the <bits>-bit fixture "sysreuse.b" installed at /bin/sysreuse
    And "/tmp/f" holds "hello"
    When a process execs /bin/sysreuse with argv "sysreuse"
    Then it prints, with the kernel's own error texts
      """
      pipe bad -1
      pipe ok 0
      stat ok 0 5 0
      stat bad -1 0 1
      fversion -1 1: not supported

      """

    Examples:
      | bits |
      | 64   |
      | 32   |

  # load through the process's namespace, brought ahead of slice 4

  @FOG_DIS_35
  Scenario Outline: load reads a module through the process's namespace and never the host's disk
    Given the <bits>-bit fixture "greet.b" installed at /tmp/greet.dis
    And the <bits>-bit fixture "sysload.b" installed at /bin/sysload
    When a process execs /bin/sysload with argv "sysload" and the host path of the greet fixture
    Then it prints, with the kernel's own error texts
      """
      namespace hello from greet
      bound hello from greet
      unbound nil: '/tmp/b/greet.dis' file does not exist
      readonly hello from greet
      writeonly nil: '/tmp/wo.dis' permission denied
      missing nil: '/dis' file does not exist
      builtin nil: module not built-in
      host nil: <no such host file>

      """

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_36
  Scenario Outline: export serves a tree on a pipe, stream copies through its mount, and an MREADONLY bind changes nothing
    Given the <bits>-bit fixture "sysexport.b" installed at /bin/sysexport
    When a process execs /bin/sysexport with argv "sysexport"
    Then it prints, with the kernel's own error texts
      """
      export 0
      mount 1
      exported
      streamed 9
      through: made
      bind 1
      write: '/tmp/fogexp/ro/f' permission denied
      read ok
      create: '/tmp/fogexp/ro/h' mounted directory forbids creation
      remove: '/tmp/fogexp/ro/g' permission denied
      both: bad arg in system call
      export file: not a directory
      done

      """

    Examples:
      | bits |
      | 64   |
      | 32   |

  # Slice 3: spawn and per-Prog environments

  @FOG_DIS_08
  Scenario Outline: A spawned Prog shares its parent's environment
    Given the <bits>-bit fixture "sysspawn.b" installed at /bin/sysspawn
    When a Prog binds /a over /b and then spawns a Prog
    Then the spawned Prog sees /a at /b
    And a descriptor either Prog opens afterwards is visible to the other

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_09
  Scenario Outline: pctl changes only the calling Prog's environment
    Given the <bits>-bit fixture "syspctl.b" installed at /bin/syspctl
    And a Prog that spawned a sibling before calling pctl(<flag>, nil)
    When the Prog changes its <group>
    Then the sibling's <group> is unchanged
    And other Fog processes see no change

    Examples:
      | flag    | group       | bits |
      | FORKNS  | namespace   | 64   |
      | NEWNS   | namespace   | 64   |
      | FORKFD  | descriptors | 64   |
      | NEWFD   | descriptors | 64   |
      | FORKENV | environment | 64   |
      | NEWENV  | environment | 64   |
      | FORKNS  | namespace   | 32   |
      | NEWNS   | namespace   | 32   |
      | FORKFD  | descriptors | 32   |
      | NEWFD   | descriptors | 32   |
      | FORKENV | environment | 32   |
      | NEWENV  | environment | 32   |

  @FOG_DIS_10
  Scenario Outline: NEWFD keeps only the descriptors in movefd
    Given the <bits>-bit fixture "sysnewfd.b" installed at /bin/sysnewfd
    And a Prog holding descriptors 0, 1, 2 and 5
    When it calls pctl(NEWFD, 1 :: 5 :: nil)
    Then it holds descriptors 1 and 5 only

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_11
  Scenario Outline: Progs are not Fog processes
    Given the <bits>-bit fixture "sysprogs.b" installed at /bin/sysprogs
    When a Dis program spawns three Progs
    Then Fog's process table holds one process for the program
    And each pctl returns a distinct id that no Fog process holds

    Examples:
      | bits |
      | 64   |
      | 32   |

  # Slice 4: load and FD finalization

  @FOG_DIS_12
  Scenario Outline: load reads a module through the Prog's namespace
    Given the <bits>-bit fixture "sysloadprog.b" installed at /bin/sysloadprog
    And a library module bound at /dis/lib/greet.dis in one Prog's namespace only
    When that Prog loads /dis/lib/greet.dis
    Then the load succeeds
    And the same load in a Prog without that binding returns nil

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_13
  Scenario Outline: Dropping the last ref FD closes the descriptor
    Given the <bits>-bit fixture "sysfdgc.b" installed at /bin/sysfdgc
    When a Dis program opens a file and drops every reference to its FD
    Then after the VM collects it the kernel no longer holds that descriptor

    Examples:
      | bits |
      | 64   |
      | 32   |

  # Slice 5: dial, announce and listen

  @FOG_DIS_38
  Scenario Outline: A Dis program announces, listens and dials through /net
    Given the <bits>-bit fixture "sysnet.b" installed at /bin/sysnet
    When a Dis program announces a TCP address, a Prog listens on it, and another Prog dials it
    Then each Connection holds the descriptors and directory Inferno's does
    And the listening Prog accepts the call and the dialer reads back what it wrote
    And a dial from a local port reaches the listener from that port
    And a dial nothing answers fails with nil descriptors

    Examples:
      | bits |
      | 64   |
      | 32   |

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
  Scenario Outline: Killing the process ends every Prog, parked or running
    Given a <bits>-bit Dis program with one Prog parked on a pipe read and one Prog in a loop
    When the Fog process is killed
    Then both Progs end, the parent's Waitmsg reports the kill
    And no descriptor of the program stays open

    Examples:
      | bits |
      | 64   |
      | 32   |

  @FOG_DIS_37
  Scenario Outline: A note other than kill ends every Prog with the note's text
    Given a <bits>-bit Dis program with one Prog parked on a pipe read and one Prog in a loop
    When the note "hangup" is written to the Fog process's /proc note file
    Then both Progs end, the parent's Waitmsg reports "hangup"
    And no descriptor of the program stays open

    Examples:
      | bits |
      | 64   |
      | 32   |
