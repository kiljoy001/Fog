@fog_kernel_mount
Feature: mount speaks 9P to a file server over a descriptor, as 9front's devmnt does
  mount(fd, afd, old, flag, aname) attaches to the file server on the other end of a descriptor
  and binds what it attached on old, then closes the descriptor. The first mount on a connection
  sends Tversion, offering 32768 bytes of data a message; every process's calls through mounts on
  that connection share it. Each request has a tag of its own, and one process at a time reads the
  replies, handing each to the request it answers, as devmnt's mountmux does. Reads and writes go
  in pieces no larger than what the open file's iounit allows, and a file's stat shows device M.
  An error from the server is the call's error. A server that hangs up fails every call still
  waiting with "mount rpc error", and every later call with "i/o on hungup channel", as its request
  cannot be written. A call cancelled while it waits is flushed, and the mount goes on. fauth asks
  the server on a descriptor to authenticate the caller, as mntauth does, and gives a descriptor,
  closed on exec, for the auth file; a mount attaches through it if its afd is a channel of the
  mount driver on the same connection, and refuses any other.

  Fog's channels name a file by its qid, so the driver does not hold a fid for each channel as
  devmnt does. An open file keeps a fid of its own until it is closed. For the files it has only
  walked to, the driver keeps the names leading to each from the attached root and at most a set
  number of fids, letting the oldest go; a file whose fid was let go is walked to again by its
  names, and if what is there now is another file, the file no longer exists.

  Background:
    Given a booted kernel
    And a 9P file server whose tree holds "notes" with "hello" and an empty directory "docs"
    And the process has the client end of a connection to it as descriptor 3

  @FOG_KERNEL_043
  Scenario: Mounting a file server makes its files the namespace's
    When the process mounts descriptor 3 on "/n"
    Then reading "/n/notes" gives "hello"
    And the names in "/n" are "docs notes"

  # Fog reads a directory again from the channel it was opened on, not through the open's fid as
  # mntread does, so an open directory keeps the qid it was walked to.
  @FOG_KERNEL_043
  Scenario: A directory whose open gives another qid is read as the directory walked to
    Given the server's directory "docs" holds "readme", and an open of it gives the root's qid, as drawterm's union /dev does
    When the process mounts descriptor 3 on "/n"
    Then the names in "/n/docs" are "readme"

  @FOG_KERNEL_043
  Scenario: A file whose open gives another qid takes it
    Given the server's tree holds the files "clone" and "ctl", an open of the first giving the qid of the second, as a clone file's gives its conversation's
    When the process mounts descriptor 3 on "/n"
    And the process opens "/n/clone" and keeps it open
    Then the qid /proc gives for what it kept open is that of "/n/ctl"

  @FOG_KERNEL_043
  Scenario: The descriptor is closed once it is mounted
    When the process mounts descriptor 3 on "/n"
    Then descriptor 3 is not open

  @FOG_KERNEL_043
  Scenario: A file created through the mount is the server's
    When the process mounts descriptor 3 on "/n" with creation
    And the process creates "/n/docs/new" holding "made"
    Then the server's "docs/new" holds "made"

  @FOG_KERNEL_044
  Scenario: A mounted file stats as the mount driver's
    When the process mounts descriptor 3 on "/n"
    Then "/n/notes" is a file of device "M"
    And "/n/docs" is a directory of device "M"

  @FOG_KERNEL_045
  Scenario: The server's error is the call's error
    Given the server refuses to open "notes" with "no way"
    When the process mounts descriptor 3 on "/n"
    And the process opens "/n/notes" for reading
    Then the call fails with "no way: '/n/notes'"

  @FOG_KERNEL_046
  Scenario: A write and a read larger than a message go in pieces
    When the process mounts descriptor 3 on "/n" with creation
    And the process writes 100000 bytes to "/n/docs/big"
    Then reading "/n/docs/big" gives the same 100000 bytes
    And no message on the connection carried more than 32768 bytes of data

  @FOG_KERNEL_047
  Scenario: Processes reading through one mount at once are each answered
    When the process mounts descriptor 3 on "/n"
    And 20 children each read "/n/notes" at once
    Then each child read "hello"
    And the connection carried one Tversion

  @FOG_KERNEL_048
  Scenario: A read cancelled while the server holds it is flushed, and the mount goes on
    Given the server holds reads of "notes" until they are released
    When the process mounts descriptor 3 on "/n"
    And the process starts reading "/n/notes"
    And the read is cancelled
    Then the read was cancelled
    And the connection carried a Tflush for the read
    And once reads are released, reading "/n/notes" gives "hello"

  @FOG_KERNEL_049
  Scenario: The driver holds no more fids than its bound for files it has only walked to
    Given the server's tree holds the files "f1" to "f10"
    And the mount driver holds at most 4 fids for walked files
    When the process mounts descriptor 3 on "/n"
    And the process stats "/n/f1" to "/n/f10"
    Then the server holds exactly 5 fids
    And stating "/n/f1" again gives the file "f1"

  @FOG_KERNEL_049
  Scenario: A file replaced on the server after its fid was let go no longer exists
    Given the server's tree holds the files "f1" to "f10"
    And the mount driver holds at most 4 fids for walked files
    When the process mounts descriptor 3 on "/n"
    And the process changes to "/n/docs"
    And the process stats "/n/f1" to "/n/f10"
    And the server's "docs" is replaced by a new directory
    Then stating "." fails with "file does not exist"

  @FOG_KERNEL_049
  Scenario: An open file keeps its fid until it is closed
    Given the server's tree holds the files "f1" to "f10"
    And the mount driver holds at most 4 fids for walked files
    When the process mounts descriptor 3 on "/n"
    And the process opens "/n/notes" for reading as descriptor 0
    And the process stats "/n/f1" to "/n/f10"
    Then reading descriptor 0 gives "hello"

  @FOG_KERNEL_050
  Scenario: A call made after the server hangs up cannot be written
    When the process mounts descriptor 3 on "/n"
    And the server hangs up
    Then reading "/n/notes" fails with "i/o on hungup channel"

  @FOG_KERNEL_050
  Scenario: A call waiting when the server hangs up fails with mount rpc error
    Given the server holds reads of "notes" until they are released
    When the process mounts descriptor 3 on "/n"
    And the process starts reading "/n/notes"
    And the server hangs up
    Then the read fails with "mount rpc error"

  @FOG_KERNEL_046
  Scenario: A read and a write go in pieces of the iounit the server gives
    Given the server gives opens an iounit of 2
    When the process mounts descriptor 3 on "/n" with creation
    And the process creates "/n/docs/new" holding "made"
    Then reading "/n/notes" gives "hello"
    And the server's "docs/new" holds "made"
    And no message on the connection carried more than 2 bytes of data

  @FOG_KERNEL_046
  Scenario Outline: An iounit of none, or of more than a message carries, is what a message carries
    Given the server gives opens an iounit of <iounit>
    When the process mounts descriptor 3 on "/n" with creation
    And the process writes 40000 bytes to "/n/docs/big"
    Then reading "/n/docs/big" gives the same 40000 bytes
    And the largest message on the connection carried 32768 bytes of data

    Examples:
      | iounit     |
      | 0          |
      | 4294967295 |

  @FOG_KERNEL_046
  Scenario: A read the server answers short ends there, and a write it takes short says so
    Given the server answers at most 2 bytes of a read and takes at most 3 of a write
    When the process mounts descriptor 3 on "/n" with creation
    Then reading "/n/notes" gives "he"
    And writing "hello" to a new "/n/docs/x" writes 3 bytes

  @FOG_KERNEL_048
  Scenario: A listing, a refused open and a failed create leave the server only the fids the mount keeps
    Given the server refuses to open "notes" with "no way"
    When the process mounts descriptor 3 on "/n" with creation
    And the process lists "/n"
    And the server's fids are counted
    And the process lists "/n"
    And the process opens "/n/notes" for reading
    And the process tries to create "/n/notes/x"
    Then the server holds the fids it had

  @FOG_KERNEL_048
  Scenario: Removing a mounted file removes it from the server, and its name walks no more
    When the process mounts descriptor 3 on "/n"
    And the server's fids are counted
    And the process stats "/n/notes"
    And the process removes "/n/notes"
    Then the server's tree has no "notes"
    And stating "/n/notes" fails with "file does not exist"
    And the server holds the fids it had

  @FOG_KERNEL_048
  Scenario: An open with ORCLOSE asks the server to remove the file when its fid is clunked
    When the process mounts descriptor 3 on "/n"
    And the process opens "/n/notes" with ORCLOSE and closes it
    Then the server was asked to open a file with ORCLOSE

  @FOG_KERNEL_044
  Scenario: Changing a mounted file's mode, by its name or by a descriptor, is the server's wstat
    When the process mounts descriptor 3 on "/n"
    And the process changes the mode of "/n/notes" to 600
    And the process opens "/n/notes" and changes its mode through the descriptor to 640
    Then the connection carried 2 Twstats

  @FOG_KERNEL_049
  Scenario: A directory far down is walked to again from the root in pieces of 16 names
    Given the server's tree holds 20 directories, one in another, and the files "f1" to "f4"
    And the mount driver holds at most 1 fids for walked files
    When the process mounts descriptor 3 on "/n"
    And the process changes to the deepest directory
    And the process stats "/n/f1" to "/n/f4"
    And the server's Twalks are counted
    Then stating "." again gives the file "d20"
    And the server's Twalks since carried 16 names and then 4

  @FOG_KERNEL_049
  Scenario Outline: A walk from the root that falls short leaves no fid on the server
    Given the server's tree holds 20 directories, one in another, and the files "f1" to "f4"
    And the mount driver holds at most 1 fids for walked files
    When the process mounts descriptor 3 on "/n"
    And the process changes to the deepest directory
    And the process stats "/n/f1" to "/n/f4"
    And the server's fids are counted
    And the server's "<directory>" loses "<child>"
    Then stating "." fails with "file does not exist"
    And the server holds the fids it had

    Examples:
      | directory                                     | child |
      | d1/d2/d3/d4/d5/d6/d7/d8/d9/d10/d11/d12/d13/d14/d15/d16/d17/d18/d19 | d20   |
      | d1/d2/d3/d4                                   | d5    |

  @FOG_KERNEL_049
  Scenario: The driver lets go of the fid used least lately
    Given the server's tree holds the directories "a", "b" and "c"
    And the mount driver holds at most 2 fids for walked files
    When the process mounts descriptor 3 on "/n"
    And the process changes to "/n/a"
    And the process stats "/n/b"
    And the process stats "."
    And the process stats "/n/c"
    And the server's Twalks are counted
    Then stating "." again walks no names

  @FOG_KERNEL_050
  Scenario: Two mounts of one connection share it, versioned once
    When the process duplicates descriptor 3 as descriptor 4
    And the process mounts descriptor 3 on "/n"
    And the process mounts descriptor 4 on "/tmp"
    Then reading "/n/notes" gives "hello"
    And reading "/tmp/notes" gives "hello"
    And the connection carried one Tversion

  @FOG_KERNEL_050
  Scenario: Unmount takes a mount by a name that opens to the channel it was mounted from, as cunmount takes one by its mchan
    When the process duplicates descriptor 3 as descriptor 5
    And the process duplicates descriptor 3 as descriptor 4
    And the process mounts descriptor 3 on "/n"
    And the process mounts descriptor 4 on "/tmp"
    And the process unmounts "#d/5" from "/tmp"
    Then reading "/n/notes" gives "hello"
    And reading "/tmp/notes" fails with "file does not exist"
    When the process tries to unmount "#d/5" from "/tmp"
    Then the call fails with "not mounted"
    When the process tries to unmount "#d/5" from "/env"
    Then the call fails with "not in union"
    When the process tries to unmount "/nothing" from "/n"
    Then the call fails with "file does not exist: '/nothing'"
    When the process tries to unmount "/env" from "/nothing"
    Then the call fails with "file does not exist: '/nothing'"
    When the process tries to unmount "/dev" from "/env"
    Then the call fails with "not in union"
    When the process unmounts "#d/5" from "/n"
    Then the names in "/n" are ""
    And the names in "#d" are "0 0ctl 1 1ctl 2 2ctl 5 5ctl"
    When the process mounts descriptor 5 on "/n"
    And the process unmounts everything from "/n"
    Then the names in "/n" are ""

  @FOG_KERNEL_050
  Scenario: Unmount finds the mount point by a name under a device, as namec does
    When the process duplicates descriptor 3 as descriptor 5
    And the process mounts descriptor 3 on "/n"
    And the process unmounts "#d/5" from "#//n"
    Then the names in "/n" are ""

  @FOG_KERNEL_050
  Scenario: A server that refuses the version refuses the mount, and the descriptor can still be closed
    Given the server refuses Tversion with "no versions here"
    When the process tries to mount descriptor 3 on "/n"
    Then the call fails with "no versions here"
    And descriptor 3 can be closed

  @FOG_KERNEL_051
  Scenario: Unmounting the last mount on a connection clunks its fids and lets the connection go, and the server sees its end
    When the process mounts descriptor 3 on "/n"
    And the process stats "/n/notes"
    And the process unmounts everything from "/n"
    Then the server holds exactly 0 fids
    And the server sees the end of the connection

  @FOG_KERNEL_051
  Scenario: Another mount on the connection keeps it until that one goes too
    When the process duplicates descriptor 3 as descriptor 4
    And the process mounts descriptor 3 on "/n"
    And the process mounts descriptor 4 on "/tmp"
    And the process unmounts everything from "/n"
    Then the server holds exactly 1 fids
    And the server is still connected
    And reading "/tmp/notes" gives "hello"
    When the process unmounts everything from "/tmp"
    Then the server sees the end of the connection

  @FOG_KERNEL_051
  Scenario: A file of the mount still open keeps it until it is closed
    When the process mounts descriptor 3 on "/n"
    And the process opens "/n/notes" and keeps it open
    And the process unmounts everything from "/n"
    Then the server is still connected
    When the process closes what it kept open
    Then the server sees the end of the connection

  @FOG_KERNEL_051
  Scenario: A namespace that still holds the mount keeps it until the last process in it exits
    When the process mounts descriptor 3 on "/n"
    And a child of the process copies its namespace and waits
    And the process unmounts everything from "/n"
    Then the server is still connected
    When that child exits
    Then the server sees the end of the connection

  @FOG_KERNEL_051
  Scenario: A process whose dot is in the mount keeps it until it changes elsewhere
    When the process mounts descriptor 3 on "/n"
    And the process changes to "/n/docs"
    And the process unmounts everything from "/n"
    Then the server is still connected
    When the process changes to "/"
    Then the server sees the end of the connection

  @FOG_KERNEL_051
  Scenario: A mount that fails lets its attach go, and the connection goes once its descriptor is closed
    When the process tries to mount descriptor 3 on "/nonesuch"
    Then the call fails with "file does not exist: '/nonesuch'"
    And the server holds exactly 0 fids
    And the server is still connected
    And descriptor 3 can be closed
    And the server sees the end of the connection

  @FOG_KERNEL_051
  Scenario: A mount made only in a namespace that ends goes with it
    When a child of the process copies its namespace, mounts descriptor 3 on "/n" and exits
    Then the server sees the end of the connection

  @FOG_KERNEL_051
  Scenario: A mount after a directory in a union is held as the union's member
    When the process mounts descriptor 3 after "/tmp"
    And the process changes to "/"
    Then the server is still connected
    And reading "/tmp/notes" gives "hello"

  @FOG_KERNEL_051
  Scenario: The fids of a mount let go are those its driver still holds, and the attach's
    Given the server's tree holds the files "f1" to "f4"
    And the mount driver holds at most 2 fids for walked files
    When the process mounts descriptor 3 on "/n"
    And the process stats "/n/f1" to "/n/f4"
    And the process unmounts everything from "/n"
    Then the server holds exactly 0 fids
    And the server sees the end of the connection

  @FOG_KERNEL_051
  Scenario: A mount whose server has hung up is unmounted all the same
    When the process mounts descriptor 3 on "/n"
    And the server hangs up
    And the process unmounts everything from "/n"
    Then the names in "/n" are ""

  Scenario: A connection let go is not used again by a later mount of the same channel
    When the process duplicates descriptor 3 as descriptor 4
    And the process mounts descriptor 3 on "/n"
    And the process unmounts everything from "/n"
    And the process mounts descriptor 4 on "/n"
    Then reading "/n/notes" gives "hello"

  @FOG_KERNEL_082
  Scenario: iounit is the unit the file server gave its open
    Given the server gives opens an iounit of 4096
    When the process mounts descriptor 3 on "/n"
    And the process opens "/n/notes" and keeps it open
    Then iounit of what it kept open is 4096

  @FOG_KERNEL_082
  Scenario: iounit of a descriptor that is not open is 0, with the kernel's error
    When the process asks the iounit of descriptor 7
    Then the call fails with "fd out of range or not open"
    And the iounit returned is 0

  @FOG_KERNEL_084
  Scenario Outline: mount refuses an empty or malformed old name as bind does, before the connection is used
    When the process tries to mount descriptor 3 on <old>
    Then the call fails as bind does for <old>
    And the server saw no request

    Examples:
      | old |
      | ""  |
      | " " |

  @FOG_KERNEL_081
  Scenario: fauth gives a channel on the connection to authenticate on, and mount attaches through it
    Given the server authenticates
    When the process authenticates on descriptor 3 for "main"
    Then the server was asked to authenticate "none" for "main"
    And reading the authentication descriptor gives "proof?"
    When the process writes "none" to the authentication descriptor
    And the process mounts descriptor 3 on "/n" for "main", authenticated
    Then reading "/n/notes" gives "hello"
    And the attach named the authentication's fid

  @FOG_KERNEL_081
  Scenario: An attach the server does not accept fails with the server's error
    Given the server authenticates
    When the process authenticates on descriptor 3 for "main"
    And the process tries to mount descriptor 3 on "/n" for "main", authenticated
    Then the call fails with "authentication failed"

  @FOG_KERNEL_081
  Scenario: A server that needs no authentication refuses fauth, and a mount without it goes on
    When the process tries to authenticate on descriptor 3 for "main"
    Then the call fails with "authentication not required"
    When the process mounts descriptor 3 on "/n"
    Then reading "/n/notes" gives "hello"
    And the attach named no fid to authenticate with

  @FOG_KERNEL_081
  Scenario: The authentication's channel is closed on exec, and closing it clunks its fid while the mount goes on
    Given the server authenticates
    When the process authenticates on descriptor 3 for "main"
    Then the authentication descriptor is closed on exec
    When the process writes "none" to the authentication descriptor
    And the process mounts descriptor 3 on "/n" for "main", authenticated
    And the process closes the authentication descriptor
    Then the server clunked the authentication's fid
    And reading "/n/notes" gives "hello"

  @FOG_KERNEL_081
  Scenario: An authentication given up before any mount lets the connection go once its descriptor is closed
    Given the server authenticates
    When the process authenticates on descriptor 3 for "main"
    And the process closes the authentication descriptor
    Then the server clunked the authentication's fid
    And the server is still connected
    And descriptor 3 can be closed
    And the server sees the end of the connection

  @FOG_KERNEL_081
  Scenario Outline: mount refuses an authentication descriptor that is not one on the connection
    Given the server authenticates
    And <afd>
    When the process tries to mount descriptor 3 on "/n" with descriptor <fd> to authenticate
    Then the call fails with "<error>"
    And the server is still connected

    Examples:
      | afd                                                           | fd | error                         |
      | the process has a pipe as descriptors 5 and 6                 | 5  | inappropriate use of fd       |
      | the process has "/tmp/f" open for reading as descriptor 5     | 5  | inappropriate use of fd       |
      | the process has a pipe as descriptors 5 and 6                 | 9  | fd out of range or not open   |
      | another connection's authentication descriptor is descriptor 5 | 5  | inappropriate use of fd       |

  @FOG_KERNEL_081
  Scenario: fauth refuses a descriptor not open to read and write, and one not open at all
    Given the process has "/tmp/f" open for reading as descriptor 5
    When the process tries to authenticate on descriptor 5 for "main"
    Then the call fails with "inappropriate use of fd"
    When the process tries to authenticate on descriptor 9 for "main"
    Then the call fails with "fd out of range or not open"
