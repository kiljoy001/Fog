@fog_rc_execution
Feature: rc runs scripts as 9front rc does
  rc runs on Fog's kernel as a program, bootstrapped by 9front's /rc/lib/rcmain, with echo and cat
  in /bin. A script runs with no input and its output and errors on one pipe, and prints what 9front
  rc prints for it. rc traps the notes plan9.c's notifyf does: one it traps runs the function named
  for it once the instruction it came in has run, and one it does not ends it.

  Background:
    Given a kernel whose /bin holds rc, echo and cat

  @FOG_RC_RUN_001
  Scenario: A simple command runs a program with its arguments
    When rc runs the script
      """
      echo hello world
      """
    Then it prints
      """
      hello world
      """

  @FOG_RC_RUN_002
  Scenario: Variables hold lists, counted, subscripted and joined
    When rc runs the script
      """
      a=(x y z)
      echo $a
      echo $#a
      echo $a(2) $a(2-) $a(1-2)
      echo $"a
      b=()
      echo $#b
      """
    Then it prints
      """
      x y z
      3
      y y z x y
      x y z
      0
      """

  @FOG_RC_RUN_003
  Scenario: Concatenation joins words and lists, with free carets
    When rc runs the script
      """
      a=x
      echo $a^y pre$a (a b)^(1 2) (a b)^c
      """
    Then it prints
      """
      xy prex a1 b2 ac bc
      """

  @FOG_RC_RUN_003
  Scenario: Lists of different lengths do not concatenate
    When rc runs the script
      """
      echo (a b)^(1 2 3)
      echo not reached
      """
    Then it prints
      """
      /tmp/s:1: mismatched list lengths in concatenation
      """

  @FOG_RC_RUN_004
  Scenario: if, if not, while, for and switch
    When rc runs the script
      """
      if(~ a a) echo yes
      if not echo no
      if(~ a b) echo yes
      if not echo no
      for(i in 1 2 3) echo $i
      x=()
      while(! ~ $#x 2) x=($x x)
      echo $x
      switch(b){
      case a
          echo a
      case b c
          echo b or c
      case *
          echo other
      }
      """
    Then it prints
      """
      yes
      no
      1
      2
      3
      x x
      b or c
      """

  @FOG_RC_RUN_005
  Scenario: && and || run on the status, and ~ sets it
    When rc runs the script
      """
      ~ a b || echo no match
      ~ a a && echo match
      ~ a b
      echo $status
      """
    Then it prints
      """
      no match
      match
      no match
      """

  @FOG_RC_RUN_006
  Scenario: Functions take their arguments as $*
    When rc runs the script
      """
      fn f { echo $#* $1 $2 }
      f a b c
      whatis f
      fn f
      whatis f
      """
    Then it prints
      """
      3 a b
      fn f {
      	echo $#* $1 $2
      }
      """

  @FOG_RC_RUN_007
  Scenario: A pipe connects a command's output to the next one's input
    When rc runs the script
      """
      echo through the pipe | cat
      echo $status
      """
    Then it prints
      """
      through the pipe

      """

  @FOG_RC_RUN_008
  Scenario: Backquotes substitute a command's output as words
    When rc runs the script
      """
      x=`{echo a b c}
      echo $#x $x(2)
      """
    Then it prints
      """
      3 b
      """

  @FOG_RC_RUN_009
  Scenario: Redirections write, append and read files
    When rc runs the script
      """
      echo one >/tmp/o
      echo two >>/tmp/o
      cat </tmp/o
      echo err >[1=2]
      """
    Then it prints
      """
      one
      two
      err
      """

  @FOG_RC_RUN_010
  Scenario: A here document substitutes variables unless its tag is quoted
    When rc runs the script
      """
      v=value
      cat <<EOF
      $v and $$
      EOF
      cat <<'EOF'
      $v
      EOF
      """
    Then it prints
      """
      value and $
      $v
      """

  @FOG_RC_RUN_011
  Scenario: A missing command is reported with the error of the last place tried, its status the child's wait message
    When rc runs the script
      """
      nonesuch
      ~ $status 'rc '[0-9]*': file does not exist: ''./nonesuch''' && echo status ok
      """
    Then it prints
      """
      /tmp/s:1: nonesuch: file does not exist: './nonesuch'
      status ok
      """

  @FOG_RC_RUN_012
  Scenario: @ runs commands in a subshell
    When rc runs the script
      """
      x=outer
      @{ x=inner; echo $x }
      echo $x
      """
    Then it prints
      """
      inner
      outer
      """

  @FOG_RC_RUN_013
  Scenario: eval, shift and builtin whatis
    When rc runs the script
      """
      eval echo evaluated
      fn g { shift; echo $* }
      g a b c
      whatis cd echo
      """
    Then it prints
      """
      evaluated
      b c
      builtin cd
      /bin/echo
      """

  @FOG_RC_RUN_014
  Scenario: Globs match the names in directories, sorted, and a glob matching nothing is itself
    When rc runs the script
      """
      echo a >/tmp/a.c; echo b >/tmp/b.c; echo x >/tmp/x.h
      echo /tmp/*.c
      echo /tmp/[ab].c /tmp/?.h /tmp/[~a].c
      echo /tmp/*.nonesuch
      echo '/tmp/*.c'
      """
    Then it prints
      """
      /tmp/a.c /tmp/b.c
      /tmp/a.c /tmp/b.c /tmp/x.h /tmp/b.c
      /tmp/*.nonesuch
      /tmp/*.c
      """

  @FOG_RC_RUN_015
  Scenario: A local assignment holds only for its command
    When rc runs the script
      """
      x=global
      fn show { echo $x }
      x=local show
      show
      """
    Then it prints
      """
      local
      global
      """

  @FOG_RC_RUN_015
  Scenario: Variables and functions are exported to the commands rc runs
    When rc runs the script
      """
      x=exported
      fn f { echo in f }
      rc -c 'echo $x; f'
      y=just-for-it rc -c 'echo $y'
      """
    Then it prints
      """
      exported
      in f
      just-for-it
      """

  @FOG_RC_RUN_016
  Scenario: Redirections close descriptors and open files for reading and writing
    When rc runs the script
      """
      echo hello >/tmp/rw
      cat <>/tmp/rw
      echo closed >[1=]
      echo after
      """
    Then it prints
      """
      hello
      echo: write error: fd out of range or not open
      after
      """

  @FOG_RC_RUN_017
  Scenario Outline: The interpreter's errors stop a script and name its line
    When rc runs the script
      """
      <line>
      echo not reached
      """
    Then it prints
      """
      /tmp/s:1: <error>
      """

    Examples:
      | line                         | error                                                   |
      | echo x >(/tmp/a /tmp/b)      | > requires singleton                                    |
      | x=() ; echo x >$x            | > requires file                                         |
      | x=(a b); echo $$x            | $ variable name not singleton!                          |
      | x=(a b); echo $#$x           | $# variable name not singleton!                         |
      | x=(a b); $x=1                | = variable name not singleton!                          |
      | x=(a b); $x=1 echo           | local variable name must be singleton                   |
      | x=(); $x                     | empty argument list                                     |
      | builtin                      | builtin: empty argument list                            |
      | echo ()^x                    | null list in concatenation                              |
      | cat </env/nonesuch           | < can't open: /env/nonesuch: file does not exist: '/env/nonesuch' |
      | echo >/nonesuch/x            | > can't create: /nonesuch/x: file does not exist: '/nonesuch'     |
      | eval                         | Usage: eval cmd ...                                     |
      | whatis                       | Usage: whatis name ...                                  |

  @FOG_RC_RUN_018
  Scenario: exit ends rc with a status, and exec runs a command in its place
    When rc runs the script
      """
      rc -c 'exit oops'
      ~ $status 'rc '[0-9]*': oops' && echo exited with oops
      rc -c 'exec echo instead; echo not reached'
      exec echo last
      echo not reached
      """
    Then it prints
      """
      exited with oops
      instead
      last
      """

  @FOG_RC_RUN_019
  Scenario: shift drops arguments, and . runs a file with arguments
    When rc runs the script
      """
      echo 'echo $0 $* $#*; shift 2; echo $*' >/tmp/dot
      . /tmp/dot a b c d
      shift x y
      echo $status
      """
    Then it prints
      """
      /tmp/dot a b c d 4
      c d
      Usage: shift [n]
      shift usage
      """

  @FOG_RC_RUN_020
  Scenario: & runs a command without waiting, and wait waits for it
    When rc runs the script
      """
      echo background >/tmp/bg &
      ~ $apid [0-9]* && echo apid set
      wait $apid
      cat /tmp/bg
      """
    Then it prints
      """
      apid set
      background
      """

  @FOG_RC_RUN_021
  Scenario: <{} gives a command's output as a file
    When rc runs the script
      """
      cat <{echo from a pipe}
      """
    Then it prints
      """
      from a pipe
      """

  @FOG_RC_RUN_022
  Scenario: A pipeline's status joins its commands' statuses
    When rc runs the script
      """
      rc -c 'exit a' | rc -c 'exit b'
      ~ $status 'rc '[0-9]*': a|rc '[0-9]*': b' && echo joined
      """
    Then it prints
      """
      joined
      """

  @FOG_RC_RUN_023
  Scenario: flag tells whether a flag is set, and sets and clears it
    When rc runs the script
      """
      flag z
      echo $status
      flag z +
      flag z && echo set
      flag z -
      flag z
      echo $status
      """
    Then it prints
      """
      flag not set
      set
      flag not set
      """

  @FOG_RC_RUN_024
  Scenario: cd changes the directory of rc and the commands it runs
    When rc runs the script
      """
      cd /tmp
      echo here >f
      cat /tmp/f
      cd /nonesuch
      echo $status
      """
    Then it prints
      """
      here
      Can't cd /nonesuch: file does not exist: '/nonesuch'
      can't cd
      """

  @FOG_RC_RUN_024
  Scenario: cd to a directory named under a device names it from the device, as the kernel's dot does
    When rc runs the script
      """
      cd '#c'; read </proc/$pid/fd; cat user; echo
      cd '#//env'; read </proc/$pid/fd
      cd ../dev; read </proc/$pid/fd
      """
    Then it prints
      """
      #c
      glenda
      #/env
      #/dev
      """

  @FOG_RC_RUN_236
  Scenario: The device #¤ refuses a capability it was not given, and anything that is not one, and each device refuses a directory opened for writing in its own words
    When rc runs the script
      """
      cd '#¤'
      echo -n alice >capuse
      echo -n alice@k >capuse
      echo -n bob@alice@k >capuse
      cat capuse
      echo -n x >caphash
      @{cat <>.}
      @{cat <>/srv}
      @{cat <>/proc}
      """
    Then it prints
      """
      echo: write error: i/o count too small
      echo: write error: invalid capability alice@k
      echo: write error: capability must match user
      cat: error reading capuse: permission denied
      echo: write error: i/o count too small
      /tmp/s:7: <> can't open: .: bad arg in system call
      /tmp/s:8: <> can't open: /srv: file is a directory: '/srv'
      /tmp/s:9: <> can't open: /proc: permission denied: '/proc'
      """

  @FOG_RC_RUN_237
  Scenario: auth/factotum keeps keys in its ctl, shows their secrets by name only, and runs pass for a client
    When rc runs the script
      """
      mkdir -p /tmp/factotum
      auth/factotum -n -m /tmp/factotum
      cd /tmp/factotum/factotum
      echo 'key proto=pass server=x user=u !password=p' >ctl
      echo 'key proto=pass server=y user=''it''''s me'' !password=''p q''' >ctl
      cat ctl
      {
          echo -n 'start proto=pass server=y role=client' >[1=3]
          cat <[0=3]; echo
          echo -n read >[1=3]
          cat <[0=3]; echo
      } <>[3]rpc
      echo 'delkey server=x' >ctl
      cat ctl
      cd /
      unmount /tmp/factotum
      """
    Then it prints
      """
      key proto=pass server=x user=u !password?
      key proto=pass server=y user='it''s me' !password?
      okcat: error reading <stdin>: no rpc pending

      ok 'it''s me' 'p q'cat: error reading <stdin>: no rpc pending

      key proto=pass server=y user='it''s me' !password?
      """

  @FOG_RC_RUN_237
  Scenario: factotum's ctl refuses what is not a key, a delkey, or debug, and ignores a comment
    When rc runs the script
      """
      mkdir -p /tmp/factotum
      auth/factotum -n -m /tmp/factotum
      cd /tmp/factotum/factotum
      echo frob >ctl
      echo >ctl
      echo -n '# a comment' >ctl
      echo -n >ctl
      echo 'key user=u' >ctl
      echo 'key proto=nonesuch user=u' >ctl
      echo 'key proto=pass user=u
      more' >ctl
      echo 'key proto=pass server=x user=u !password=p' >ctl
      echo 'delkey server=nonesuch' >ctl
      echo 'delkey !password=p' >ctl
      echo 'delkey !password?' >ctl
      echo debug >ctl
      cat ctl
      cd /
      unmount /tmp/factotum
      """
    Then it prints
      """
      echo: write error: unknown verb
      echo: write error: unknown verb
      echo: write error: key without protos
      echo: write error: unknown proto nonesuch
      echo: write error: multiline write not allowed
      echo: write error: found no keys to delete
      echo: write error: only !private? patterns are allowed for private fields
      0: no key matches    
      0: failure no key matches  
      """

  @FOG_RC_RUN_237
  Scenario: factotum's rpc answers each verb, and asks for a key it does not have
    When rc runs the script
      """
      mkdir -p /tmp/factotum
      auth/factotum -n -m /tmp/factotum
      cd /tmp/factotum/factotum
      echo 'key proto=pass server=x user=u !password=p' >ctl
      fn rpc {
          echo -n $* >[1=3]
          cat <[0=3] >[2]/dev/null
          echo
      }
      {
          rpc read
          rpc start
          rpc start 'proto=nonesuch'
          rpc frob
          rpc start 'proto=pass server=z role=client'
          rpc start 'proto=pass server=x role=client'
          rpc attr
          rpc write x
          rpc authinfo
          rpc read x
          echo -n start >[1=3]
          echo -n start >[1=3]
          read -c 10 <[0=3]
      } <>[3]rpc
      cd /
      unmount /tmp/factotum
      """
    Then it prints
      """
      error no current protocol
      error did not specify proto
      error unknown protocol nonesuch
      error unknown verb
      needkey !password? proto=pass server=z user?
      ok
      ok proto=pass server=x role=client user=u
      phase protocol phase error: write in state 0
      error authentication unfinished
      error read needs no parameters
      echo: write error: rpc already pending; read to clear
      read: error reading <stdin>: rpc read too small
      """

  @FOG_RC_RUN_237
  Scenario: factotum's log, needkey and confirm open once at a time
    When rc runs the script
      """
      mkdir -p /tmp/factotum
      auth/factotum -n -m /tmp/factotum
      cd /tmp/factotum/factotum
      for(f in log needkey confirm)
          @{ echo -n >[1=3] } <>[3]$f <>[4]$f
      @{ echo -n >[1=3] } <>[3]ctl <>[4]ctl && echo ctl twice
      cd /
      unmount /tmp/factotum
      """
    Then it prints
      """
      /tmp/s:5: <> can't open: log: permission denied: 'log'
      /tmp/s:5: <> can't open: needkey: file in use: 'needkey'
      /tmp/s:5: <> can't open: confirm: file in use: 'confirm'
      ctl twice
      """

  @FOG_RC_RUN_237
  Scenario: factotum's proto lists the protocols Fog's factotum speaks, one a line
    Given 9front's factotum speaks protocols Fog's does not, so this runs on Fog alone
    When rc runs the script
      """
      mkdir -p /tmp/factotum
      auth/factotum -n -m /tmp/factotum
      cat /tmp/factotum/factotum/proto
      unmount /tmp/factotum
      """
    Then it prints
      """
      p9any
      dp9ik
      pass
      """

  @FOG_RC_RUN_238
  Scenario: mntgen makes any name walked to in its directory a directory, as boot's do on /n and /mnt
    When rc runs the script
      """
      test -d /n/anything && echo /n makes what is asked of it
      test -d /mnt/factotum && echo /mnt has factotum
      test -f /n/anything || echo not as a file
      mkdir -p /tmp/gen
      mntgen /tmp/gen
      test -d /tmp/gen/x/.. && echo and so does a mntgen of its own
      test -d /tmp/gen/x/y || echo with nothing in what it makes
      unmount /tmp/gen
      mntgen -x
      ~ $status *usage && echo usage
      """
    Then it prints
      """
      /n makes what is asked of it
      /mnt has factotum
      not as a file
      and so does a mntgen of its own
      with nothing in what it makes
      mntgen [-s srvname] [mtpt]
      usage
      """

  @FOG_RC_RUN_237
  Scenario: auth/factotum mounts itself on /mnt/factotum unless given a mount point
    When rc runs the script
      """
      auth/factotum -n
      echo 'key proto=pass server=x user=u !password=p' >/mnt/factotum/ctl
      cat /mnt/factotum/ctl
      unmount /mnt/factotum
      """
    Then it prints
      """
      key proto=pass server=x user=u !password?
      """

  @FOG_RC_RUN_025
  Scenario: if not must follow an if
    When rc runs the script
      """
      if not echo x
      echo not reached
      """
    Then it prints
      """
      /tmp/s:2: `if not' does not follow `if(...)'
      """

  @FOG_RC_RUN_025
  Scenario: A switch must start with a case
    When rc runs the script
      """
      switch(a){ echo x }
      echo not reached
      """
    Then it prints
      """
      /tmp/s:2: case missing in switch
      """

  @FOG_RC_RUN_026
  Scenario: while with an empty condition loops until something leaves it
    When rc runs the script
      """
      @{ x=(); while() { x=($x x); if(~ $#x 3) exit } }
      echo done
      """
    Then it prints
      """
      done
      """

  @FOG_RC_RUN_026
  Scenario: for without in loops over $*
    When rc runs the script
      """
      fn f { for(i) echo $i }
      f a b
      """
    Then it prints
      """
      a
      b
      """

  @FOG_RC_RUN_027
  Scenario: rc -e exits when a command fails
    When rc runs the script
      """
      rc -e -c 'echo a; ~ a b; echo not reached'
      ~ $status 'rc '[0-9]*': no match' && echo stopped
      """
    Then it prints
      """
      a
      stopped
      """

  @FOG_RC_RUN_028
  Scenario: A backquote may split at bytes it names
    When rc runs the script
      """
      x=`:{echo a:b:c}
      echo $#x $x(1) $x(2)
      """
    Then it prints
      """
      3 a b
      """

  @FOG_RC_RUN_029
  Scenario: Globs match UTF-8 characters and classes of them
    When rc runs the script
      """
      echo >/tmp/ä.u; echo >/tmp/β.u; echo >/tmp/ab.u
      echo /tmp/?.u
      echo /tmp/[α-ω].u /tmp/[~α-ω].u
      """
    Then it prints
      """
      /tmp/ä.u /tmp/β.u
      /tmp/β.u /tmp/ä.u
      """

  @FOG_RC_RUN_030
  Scenario: whatis prints values, quoted as rc reads them
    When rc runs the script
      """
      x='a b'; y=(1 'two words' ''); z=plain
      whatis x y z
      """
    Then it prints
      """
      x='a b'
      y=(1 'two words' '')
      z=plain
      """

  @FOG_RC_RUN_031
  Scenario: sigexit runs when rc exits
    When rc runs the script
      """
      fn sigexit { echo bye }
      echo hello
      """
    Then it prints
      """
      hello
      bye
      """

  @FOG_RC_RUN_032
  Scenario: A here document substitutes arguments and stops a name at a caret
    When rc runs the script
      """
      fn f {
      cat <<EOF
      $1 $2^x $3 $#*
      EOF
      }
      f a b
      """
    Then it prints
      """
      a bx  #*
      """

  @FOG_RC_RUN_033
  Scenario: A value's count and a missing value
    When rc runs the script
      """
      fn f { echo $#1 $#3 }
      f a b
      echo $"nonesuch
      """
    Then it prints
      """
      1 0

      """

  @FOG_RC_RUN_034
  Scenario: A command may read from several <{}
    When rc runs the script
      """
      cat <{echo a} <{echo b}
      """
    Then it prints
      """
      a
      b
      """

  @FOG_RC_RUN_035
  Scenario Outline: The builtins report misuse
    When rc runs the script
      """
      <line>
      echo $status
      """
    Then it prints
      """
      <output>
      """

    Examples:
      | line          | output                                          |
      | cd a b        | Usage: cd [directory]\ncan't cd                 |
      | home=(); cd   | Can't cd -- $home empty\ncan't cd               |
      | flag a b c    | /tmp/s:1: Usage: flag [letter] [+-]             |
      | wait a b      | /tmp/s:1: Usage: wait [pid]                     |
      | . -z x        | /tmp/s:1: Usage: . [-biq] file [arg ...]        |
      | .             | /tmp/s:1: Usage: . [-biq] file [arg ...]        |
      | . /nonesuch   | /tmp/s:1: . can't open: /nonesuch: file does not exist: '/nonesuch' |
      | exec          | /tmp/s:1: exec: empty argument list             |
      | rfork z       | Usage: rfork [fnesFNEm]\nrfork usage            |
      | rfork fF      | /bin/rc: rfork failed\nrfork failed             |

  @FOG_RC_RUN_036
  Scenario: cd without an argument goes to $home, and $cdpath finds directories
    When rc runs the script
      """
      home=/tmp
      cd
      echo at home >f
      cat /tmp/f
      cdpath=(/ /tmp)
      cd env
      """
    Then it prints
      """
      at home
      /env
      """

  @FOG_RC_RUN_037
  Scenario: exit with more than a status complains and exits anyway
    When rc runs the script
      """
      rc -c 'exit a b'
      ~ $status 'rc '[0-9]*': a' && echo exited
      """
    Then it prints
      """
      Usage: exit [status]
      Exiting anyway
      exited
      """

  @FOG_RC_RUN_038
  Scenario Outline: rc's flags are checked as getflags does
    When rc runs the script
      """
      rc <flags>
      """
    Then it prints
      """
      <error>
      Usage: rc [-srdiIlxebpvV] [-c arg] [-m command] [file [arg ...]]
      """

    Examples:
      | flags | error                        |
      | -z    | Illegal flag -z              |
      | -c    | Flag -c: too few arguments   |
      | -ee   | Flag -e: set twice           |

  @FOG_RC_RUN_038
  Scenario: rc -p uses /bin alone as its path, and a flag's argument may follow it in the same word
    When rc runs the script
      """
      rc -p '-cecho $path'
      """
    Then it prints
      """
      /bin
      """

  @FOG_RC_RUN_039
  Scenario: rc -s prints a failed status before reading the next command
    When rc runs the script
      """
      echo '~ a b' >/tmp/t
      echo 'echo next' >>/tmp/t
      rc -s /tmp/t
      """
    Then it prints
      """
      status='flag not set'
      status='flag not set'
      status='no match'
      next
      """

  @FOG_RC_RUN_040
  Scenario: wait with no argument waits for every child
    When rc runs the script
      """
      echo late >/tmp/w &
      wait
      cat /tmp/w
      """
    Then it prints
      """
      late
      """

  @FOG_RC_RUN_041
  Scenario: Globs match across directories and match names starting with a dot
    When rc runs the script
      """
      mkdir /tmp/g /tmp/g/d1 /tmp/g/d2 /tmp/g/.h
      echo >/tmp/g/d1/f; echo >/tmp/g/d2/f; echo >/tmp/g/d2/x; echo >/tmp/g/.dot
      echo /tmp/g/*
      echo /tmp/g/.*
      echo /tmp/g/d*/f
      echo /tmp/g/*/
      echo /tmp//g/d1/*
      """
    Then it prints
      """
      /tmp/g/.dot /tmp/g/.h /tmp/g/d1 /tmp/g/d2
      /tmp/g/.dot /tmp/g/.h
      /tmp/g/d1/f /tmp/g/d2/f
      /tmp/g/.h/ /tmp/g/d1/ /tmp/g/d2/
      /tmp//g/d1/f
      """

  @FOG_RC_RUN_042
  Scenario: mkdir makes directories, and with -p the directories along the way
    When rc runs the script
      """
      mkdir /tmp/m /tmp/m
      ~ $status 'mkdir '[0-9]*': error' && echo error status
      mkdir -p /tmp/p/q/r
      echo >/tmp/p/q/r/f && echo made
      mkdir -m 700 /tmp/n && echo with mode
      mkdir -z
      mkdir /nonesuch/x
      """
    Then it prints
      """
      mkdir: /tmp/m already exists
      error status
      made
      with mode
      usage: mkdir [-p] [-m mode] dir...
      mkdir: can't create /nonesuch/x: file does not exist: '/nonesuch'
      """

  @FOG_RC_RUN_043
  Scenario: rc -i prompts for each command and for each line that continues one
    When rc -i reads the script
      """
      echo one
      if(~ a a) {
      echo two
      }
      echo (
      echo after error
      """
    Then it prints, ending with a prompt
      """
      % one
      % 		two
      % /fd/0:6: syntax error
      % after error
      % 
      """

  @FOG_RC_RUN_044
  Scenario: rc -r traces each instruction with its stacks, as 9front rc does
    When rc runs the script
      """
      rc -r -c 'x=(a b); fn f { echo $#* $1 }; switch($x(1)){case a*; y=$"x}; ~ $y *b && x=(); while(! ~ $#x 2) x=($x 1); for(i in $x) z=$i; if(~ $z 1) y=one; if not y=other; f $z $y'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('x=(a b); fn f { echo $#* $1 }; switch($x(1)){case a*; y=$"x}; ~ $y *b && x=(); while(! ~ $#x 2) x=($x 1); for(i in $x) z=$i; if(~ $z 1) y=one; if not y=other; f $z $y')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval 'x=(a b); fn f { echo $#* $1 }; switch($x(1)){case a*; y=$"x}; ~ $y *b && x=(); while(! ~ $#x 2) x=($x 1); for(i in $x) z=$i; if(~ $z 1) y=one; if not y=other; f $z $y')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 7 Xword (b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 9 Xmark (a b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 10 Xword () (a b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 12 Xassign (x) (a b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 13 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 14 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 16 Xfn (f)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 34 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 35 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 36 Xword () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 38 Xmark (x) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 39 Xword () (x) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 41 F (1) (x) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 42 Xqw (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 43 Xjump (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 47 Xmark (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 48 Xword () (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 50 Xcase ('a\u0001*') (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 52 Xmark (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 53 Xmark () (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 54 Xmark () () (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 55 Xword () () () (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 57 Xdol (x) () () (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 58 Xqw (a b) () (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 59 Xpush ('a b') () (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 60 Xmark ('a b') (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 61 Xword () ('a b') (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 63 Xassign (y) ('a b') (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 64 Xjump (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 45 Xjump (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 66 Xpopm (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 67 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 68 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 70 Xmark ('\u0001*b')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 71 Xmark () ('\u0001*b')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 72 Xword () () ('\u0001*b')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 74 Xdol (y) () ('\u0001*b')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 75 Xqw ('a b') ('\u0001*b')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 76 Xmatch ('a b') ('\u0001*b')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 77 Xtrue
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 79 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 80 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 81 Xword () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 83 Xassign (x) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 84 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 85 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 87 Xmark (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 88 Xmark () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 89 Xword () () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 91 Xcount (x) () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 92 Xqw (0) (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 93 Xmatch (0) (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 94 Xbang
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 95 Xtrue
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 97 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 98 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 100 Xmark (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 101 Xword () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 103 Xdol (x) (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 104 Xmark (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 105 Xword () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 107 Xassign (x) (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 108 Xjump
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 84 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 85 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 87 Xmark (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 88 Xmark () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 89 Xword () () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 91 Xcount (x) () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 92 Xqw (1) (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 93 Xmatch (1) (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 94 Xbang
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 95 Xtrue
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 97 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 98 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 100 Xmark (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 101 Xword () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 103 Xdol (x) (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 104 Xmark (1 1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 105 Xword () (1 1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 107 Xassign (x) (1 1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 108 Xjump
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 84 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 85 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 87 Xmark (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 88 Xmark () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 89 Xword () () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 91 Xcount (x) () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 92 Xqw (2) (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 93 Xmatch (2) (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 94 Xbang
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 95 Xtrue
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 110 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 111 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 112 Xword () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 114 Xdol (x) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 115 Xmark (1 1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 116 Xmark () (1 1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 117 Xword () () (1 1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 119 Xlocal (i) () (1 1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 120 Xfor (1 1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 122 Xmark (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 123 Xmark () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 124 Xword () () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 126 Xdol (i) () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 127 Xmark (1) (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 128 Xword () (1) (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 130 Xassign (z) (1) (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 131 Xjump (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 120 Xfor (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 122 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 123 Xmark () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 124 Xword () () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 126 Xdol (i) () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 127 Xmark (1) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 128 Xword () (1) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 130 Xassign (z) (1) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 131 Xjump ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 120 Xfor ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 133 Xunlocal
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 134 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 135 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 137 Xmark (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 138 Xmark () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 139 Xword () () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 141 Xdol (z) () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 142 Xqw (1) (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 143 Xmatch (1) (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 144 Xif
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 146 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 147 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 149 Xmark (one)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 150 Xword () (one)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 152 Xassign (y) (one)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 153 Xwastrue
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 154 Xifnot
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 163 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 164 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 165 Xword () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 167 Xdol (y) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 168 Xmark (one)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 169 Xword () (one)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 171 Xdol (z) (one)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 172 Xword (1 one)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 174 Xsimple (f 1 one)
      /rc/lib/rcmain:24 *eval* pid N cycle C 19 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 21 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 22 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 23 Xword () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 25 Xdol (1) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 26 Xmark (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 27 Xword () (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 29 Xcount ('*') (1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 30 Xword (2 1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 32 Xsimple (echo 2 1)
      2 1
      """

  @FOG_RC_RUN_045
  Scenario: rc -r traces it as 9front rc does: A here document's text is substituted from arguments and variables
    When rc runs the script
      """
      rc -r -c 'fn f { cat <<EOF
      $1 $2^x $#* $$ $3
      EOF
      }; f a b'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('fn f { cat <<EOF
      $1 $2^x $#* $$ $3
      EOF
      }; f a b')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval 'fn f { cat <<EOF
      $1 $2^x $#* $$ $3
      EOF
      }; f a b')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 7 Xfn (f)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 21 Xsrcline
      /rc/lib/rcmain:24 *eval*:4 pid N cycle C 23 Xmark
      /rc/lib/rcmain:24 *eval*:4 pid N cycle C 24 Xword ()
      /rc/lib/rcmain:24 *eval*:4 pid N cycle C 26 Xword (b)
      /rc/lib/rcmain:24 *eval*:4 pid N cycle C 28 Xword (a b)
      /rc/lib/rcmain:24 *eval*:4 pid N cycle C 30 Xsimple (f a b)
      /rc/lib/rcmain:24 *eval* pid N cycle C 10 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 12 Xhere
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 15 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 16 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 18 Xsimple (cat)
      a bx #* $ 
      """

  @FOG_RC_RUN_046
  Scenario: rc -r traces it as 9front rc does: Redirections are pushed and popped around a builtin
    When rc runs the script
      """
      rc -r -c 'fn g {}; whatis g >/tmp/o >[2=1] >[3=]; whatis g >>/tmp/o; cat <>/tmp/o'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('fn g {}; whatis g >/tmp/o >[2=1] >[3=]; whatis g >>/tmp/o; cat <>/tmp/o')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval 'fn g {}; whatis g >/tmp/o >[2=1] >[3=]; whatis g >>/tmp/o; cat <>/tmp/o')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 7 Xfn (g)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 13 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 14 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 16 Xwrite (/tmp/o)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 18 Xdup
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 21 Xclose
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 23 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 24 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 26 Xword (g)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 28 Xsimple (whatis g)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 29 Xpopredir
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 30 Xpopredir
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 31 Xpopredir
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 32 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 33 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 35 Xappend (/tmp/o)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 37 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 38 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 40 Xword (g)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 42 Xsimple (whatis g)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 43 Xpopredir
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 44 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 45 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 47 Xrdwr (/tmp/o)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 49 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 50 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 52 Xsimple (cat)
      fn g {
      	
      }
      fn g {
      	
      }
      """

  @FOG_RC_RUN_047
  Scenario: rc -r traces it as 9front rc does: An error unwinds the threads that are not reading commands
    When rc runs the script
      """
      rc -r -c 'fn f { x=(a b); whatis $$x }; f'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('fn f { x=(a b); whatis $$x }; f')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval 'fn f { x=(a b); whatis $$x }; f')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 7 Xfn (f)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 32 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 33 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 35 Xsimple (f)
      /rc/lib/rcmain:24 *eval* pid N cycle C 10 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 12 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 13 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 15 Xword (b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 17 Xmark (a b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 18 Xword () (a b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 20 Xassign (x) (a b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 21 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 22 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 23 Xmark () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 24 Xword () () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 26 Xdol (x) () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 27 Xdol (a b) ()
      /rc/lib/rcmain:24 *eval*:1: $ variable name not singleton!
      """

  @FOG_RC_RUN_048
  Scenario: rc -r traces it as 9front rc does: Locals, subscripts and joined values
    When rc runs the script
      """
      rc -r -c 'fn f { y=($*(2-) $*(1)) z=$"* whatis y z }; f a b c'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('fn f { y=($*(2-) $*(1)) z=$"* whatis y z }; f a b c')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval 'fn f { y=($*(2-) $*(1)) z=$"* whatis y z }; f a b c')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 7 Xfn (f)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 54 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 55 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 57 Xword (c)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 59 Xword (b c)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 61 Xword (a b c)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 63 Xsimple (f a b c)
      /rc/lib/rcmain:24 *eval* pid N cycle C 10 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 12 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 13 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 14 Xword () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 16 Xmark ('*') ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 17 Xword () ('*') ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 19 F (1) ('*') ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 20 Xmark (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 21 Xword () (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 23 Xmark ('*') (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 24 Xword () ('*') (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 26 F (2-) ('*') (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 27 Xmark (b c a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 28 Xword () (b c a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 30 Xlocal (y) (b c a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 31 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 32 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 33 Xmark () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 34 Xword () () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 36 Xdol ('*') () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 37 Xqw (a b c) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 38 Xpush ('a b c') ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 39 Xmark ('a b c')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 40 Xword () ('a b c')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 42 Xlocal (z) ('a b c')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 43 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 44 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 46 Xword (z)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 48 Xword (y z)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 50 Xsimple (whatis y z)
      y=(b c a)
      z='a b c'
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 51 Xunlocal
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 52 Xunlocal
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 53 Xreturn
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 64 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      """

  @FOG_RC_RUN_049
  Scenario: rc -r traces it as 9front rc does: A glob is replaced by the names it matches
    When rc runs the script
      """
      rc -r -c 'whatis whatis >/tmp/q1; whatis whatis >/tmp/q2; for(i in /tmp/q*) whatis i; echo /tmp/q? /tmp/nomatch*'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('whatis whatis >/tmp/q1; whatis whatis >/tmp/q2; for(i in /tmp/q*) whatis i; echo /tmp/q? /tmp/nomatch*')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval 'whatis whatis >/tmp/q1; whatis whatis >/tmp/q2; for(i in /tmp/q*) whatis i; echo /tmp/q? /tmp/nomatch*')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 7 Xwrite (/tmp/q1)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 9 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 10 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 12 Xword (whatis)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 14 Xsimple (whatis whatis)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 15 Xpopredir
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 16 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 17 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 19 Xwrite (/tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 21 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 22 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 24 Xword (whatis)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 26 Xsimple (whatis whatis)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 27 Xpopredir
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 28 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 29 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 31 Xglob ('/tmp/q\u0001*')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 32 Xmark (/tmp/q1 /tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 33 Xmark () (/tmp/q1 /tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 34 Xword () () (/tmp/q1 /tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 36 Xlocal (i) () (/tmp/q1 /tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 37 Xfor (/tmp/q1 /tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 39 Xmark (/tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 40 Xword () (/tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 42 Xword (i) (/tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 44 Xsimple (whatis i) (/tmp/q2)
      i=/tmp/q1
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 45 Xjump (/tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 37 Xfor (/tmp/q2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 39 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 40 Xword () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 42 Xword (i) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 44 Xsimple (whatis i) ()
      i=/tmp/q2
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 45 Xjump ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 37 Xfor ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 47 Xunlocal
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 48 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 49 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 51 Xword ('/tmp/nomatch\u0001*')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 53 Xword ('/tmp/q\u0001?' '/tmp/nomatch\u0001*')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 55 Xglob (echo '/tmp/q\u0001?' '/tmp/nomatch\u0001*')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 56 Xsimple (echo /tmp/q1 /tmp/q2 '/tmp/nomatch*')
      /tmp/q1 /tmp/q2 /tmp/nomatch*
      """

  @FOG_RC_RUN_051
  Scenario: rc -r traces it as 9front rc does: sigexit runs when rc exits
    When rc runs the script
      """
      rc -r -c 'fn sigexit { whatis sigexit }; exit oops'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('fn sigexit { whatis sigexit }; exit oops')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval 'fn sigexit { whatis sigexit }; exit oops')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 7 Xfn (sigexit)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 19 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 20 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 22 Xword (oops)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 24 Xsimple (exit oops)
      /rc/lib/rcmain:24 *eval* pid N cycle C 10 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 12 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 13 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 15 Xword (sigexit)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 17 Xsimple (whatis sigexit)
      fn sigexit {
      	whatis sigexit
      }
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 18 Xreturn
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 24 Xsimple (exit oops)
      """

  @FOG_RC_RUN_052
  Scenario: rc -r traces it as 9front rc does: rc -e exits on a false status
    When rc runs the script
      """
      rc -r -e -c '~ a a; ~ a b; whatis notreached'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('~ a a; ~ a b; whatis notreached')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval '~ a a; ~ a b; whatis notreached')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 7 Xmark (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 8 Xword () (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 10 Xqw (a) (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 11 Xmatch (a) (a)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 12 Xeflag
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 13 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 14 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 16 Xmark (b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 17 Xword () (b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 19 Xqw (a) (b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 20 Xmatch (a) (b)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 21 Xeflag
      """

  @FOG_RC_RUN_053
  Scenario: A file redirection keeps its descriptor from a dup that would overwrite it
    When rc runs the script
      """
      {echo hi >/tmp/a} >[3=1]; cat /tmp/a
      """
    Then it prints
      """
      hi
      """

  @FOG_RC_RUN_054
  Scenario: . reads /dev/stdin from descriptor 0 where there is no such file
    When rc runs the script
      """
      . /dev/stdin; echo ok
      """
    Then it prints
      """
      ok
      """

  @FOG_RC_RUN_055
  Scenario: . takes -- as the end of its flags
    When rc runs the script
      """
      echo 'echo $*' >/tmp/d; . -- /tmp/d a b
      """
    Then it prints
      """
      a b
      """

  @FOG_RC_RUN_056
  Scenario: builtin runs a builtin even when a function has its name
    When rc runs the script
      """
      fn cd { echo not this }; builtin cd /tmp; echo x >f; cat /tmp/f; builtin
      """
    Then it prints
      """
      x
      /tmp/s:1: builtin: empty argument list
      """

  @FOG_RC_RUN_057
  Scenario: shift takes a signed count
    When rc runs the script
      """
      fn f { shift +1; echo $*; shift -1; echo $* }; f a b c
      """
    Then it prints
      """
      b c
      b c
      """

  @FOG_RC_RUN_058
  Scenario: rfork without flags, and with too many arguments
    When rc runs the script
      """
      rfork; echo $status ok; rfork a b; echo $status
      """
    Then it prints
      """
       ok
      Usage: rfork [fnesFNEm]
      rfork usage
      """

  @FOG_RC_RUN_059
  Scenario: rfork F leaves rc with no descriptors
    When rc runs the script
      """
      rc -c 'rfork F; exit done'; ~ $status *done && echo cleared
      """
    Then it prints
      """
      cleared
      """

  @FOG_RC_RUN_060
  Scenario: cd to a missing home
    When rc runs the script
      """
      home=/nonesuch; cd; echo $status
      """
    Then it prints
      """
      Can't cd /nonesuch: file does not exist: '/nonesuch'
      can't cd
      """

  @FOG_RC_RUN_061
  Scenario: Globs in the current directory, UTF-8 of three and four bytes, missing directories and broken classes
    When rc runs the script
      """
      mkdir /tmp/h; cd /tmp/h; echo >ab; echo >€.u; echo >😀.u; echo *; echo ?.u; echo /nonesuch/*; ~ a [a; echo $status; ~ a [a-; echo $status
      """
    Then it prints
      """
      ab €.u 😀.u
      €.u 😀.u
      /nonesuch/*
      no match
      no match
      """

  @FOG_RC_RUN_062
  Scenario: rc exits successfully when its status was cleared
    When rc runs the script
      """
      rc -c 'status=()'; echo $status ok
      """
    Then it prints
      """
       ok
      """

  @FOG_RC_RUN_063
  Scenario: >> creates a file that is missing
    When rc runs the script
      """
      echo a >>/tmp/new; cat /tmp/new; echo b >>/nonesuch/x
      """
    Then it prints
      """
      a
      /tmp/s:1: >> can't open: /nonesuch/x: file does not exist: '/nonesuch'
      """

  @FOG_RC_RUN_064
  Scenario: rc -x prints each simple command
    When rc runs the script
      """
      rc -x -c 'echo a'
      """
    Then it prints
      """
      . -bq /rc/lib/rcmain
      flag p
      finit
      . -bq '/env/fn#sigexit'
      flag l
      eval 'echo a'
      echo a
      a
      """

  @FOG_RC_RUN_065
  Scenario: rc -I is not interactive
    When rc runs the script
      """
      rc -I -c 'flag i || echo not interactive'
      """
    Then it prints
      """
      not interactive
      """

  @FOG_RC_RUN_066
  Scenario: Names starting with ./ or ../ are not looked up in $path
    When rc runs the script
      """
      ./nonesuch; ../nonesuch; .nonesuch
      """
    Then it prints
      """
      /tmp/s:1: ./nonesuch: file does not exist: './nonesuch'
      /tmp/s:1: ../nonesuch: file does not exist: '../nonesuch'
      /tmp/s:1: .nonesuch: file does not exist: './.nonesuch'
      """

  @FOG_RC_RUN_067
  Scenario: A here document joins a list's words with spaces
    When rc runs the script
      """
      x=(a b); cat <<EOF
      $x
      EOF
      """
    Then it prints
      """
      a b
      """

  @FOG_RC_RUN_068
  Scenario: A case may hold any command, and the last case may stand alone
    When rc runs the script
      """
      switch(abc){
      case a*
      	if(~ 1 1) echo inside
      case b
      	echo b
      }
      switch(z){
      case a
      	echo a
      case z
      	echo last
      }
      switch(q){
      case a
      	echo a
      case q
      }
      switch(a){case a}
      echo not reached
      """
    Then it prints
      """
      inside
      last
      /tmp/s:19: case missing in switch
      """

  @FOG_RC_RUN_069
  Scenario: A local's end puts the variable back in the environment
    When rc runs the script
      """
      x=g; x=l rc -c 'echo $x'; rc -c 'echo $x'
      """
    Then it prints
      """
      l
      g
      """

  @FOG_RC_RUN_070
  Scenario: <{} names the lowest free descriptor
    When rc runs the script
      """
      echo <{echo} >/tmp/fd1; {echo <{echo}} >[3]/dev/null; cat /tmp/fd1; echo <{echo} <{echo}
      """
    Then it prints
      """
      /fd/6
      /fd/5
      /fd/7 /fd/4
      """

  @FOG_RC_RUN_071
  Scenario: A command over two lines has one source line
    When rc runs the script
      """
      rc -r -c 'if(
      ~ a a) whatis x'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('if(
      ~ a a) whatis x')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval 'if(
      ~ a a) whatis x')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 7 Xmark (a)
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 8 Xword () (a)
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 10 Xqw (a) (a)
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 11 Xmatch (a) (a)
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 12 Xif
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 14 Xmark
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 15 Xword ()
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 17 Xword (x)
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 19 Xsimple (whatis x)
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 20 Xwastrue
      /rc/lib/rcmain:24 *eval*:2 pid N cycle C 21 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      """

  @FOG_RC_RUN_072
  Scenario: An interactive rc reports errors and goes on
    When rc -i reads the script
      """
      echo ()^x
      echo (a b)^(1 2 3)
      x=(a b); echo $$x
      echo $#$x
      $x=1
      $x=1 echo
      exec
      . -z
      . /nonesuch
      flag a b c
      wait a b
      eval
      whatis
      builtin
      y=(); $y
      prompt=(pp)
      echo after prompt
      prompt=()
      echo default prompt
      """
    Then it prints, ending with a prompt
      """
      % /fd/0:1: null list in concatenation
      % /fd/0:2: mismatched list lengths in concatenation
      % /fd/0:3: $ variable name not singleton!
      % /fd/0:4: $# variable name not singleton!
      % /fd/0:5: = variable name not singleton!
      % /fd/0:6: local variable name must be singleton
      % /fd/0:7: exec: empty argument list
      % /fd/0:8: Usage: . [-biq] file [arg ...]
      % /fd/0:9: . can't open: /nonesuch: file does not exist: '/nonesuch'
      % /fd/0:10: Usage: flag [letter] [+-]
      % /fd/0:11: Usage: wait [pid]
      % /fd/0:12: Usage: eval cmd ...
      % /fd/0:13: Usage: whatis name ...
      % /fd/0:14: builtin: empty argument list
      % /fd/0:15: empty argument list
      % ppafter prompt
      pp% default prompt
      % 
      """

  @FOG_RC_RUN_073
  Scenario: if not inside a block does not follow the if before it
    When rc runs the script
      """
      if(~ a a) echo a; {if not echo b}
      echo next
      """
    Then it prints
      """
      /tmp/s:2: `if not' does not follow `if(...)'
      """

  @FOG_RC_RUN_074
  Scenario: Glob characters in names that are not patterns are plain
    When rc runs the script
      """
      fn zz* { echo star }; zz*; 'x*'=1; echo $(x^*); y*=2; echo $'y*'; z*=3 whatis 'z*'; fn f { echo $"* $*(2) }; f a b
      """
    Then it prints
      """
      star
      1
      2
      z*=3
      a b b
      """

  @FOG_RC_RUN_075
  Scenario: A variable's /env file keeps no more of a long name than fits in 127 bytes with /env/
    When rc runs the script
      """
      a=aaaaaaaaaa; n=$a^$a^$a^$a^$a^$a^$a^$a^$a^$a^$a^$a^$a; m=$a^$a^$a^$a^$a^$a^$a^$a^$a^$a^$a^$a^aa; $n=v; rc -c 'whatis '^$m
      """
    Then it prints
      """
      aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa=v
      """

  @FOG_RC_RUN_076
  Scenario: A here document needs a /tmp where files can be made
    When rc runs the script
      """
      bind /dev /tmp
      cat <<EOF
      x
      EOF
      """
    Then it prints
      """
      /tmp/s:2: << can't get temp file: /tmp/hereN: mounted directory forbids creation: '/tmp/hereN'
      """

  @FOG_RC_RUN_077
  Scenario: bind reports what it cannot bind
    When rc runs the script
      """
      echo >/tmp/f
      bind
      bind -ab /tmp /tmp
      bind /nonesuch /tmp
      bind /tmp /nonesuch
      bind /tmp/f /dev
      bind -q /nonesuch /tmp; echo $status
      bind -z a b
      mkdir /tmp/b1 /tmp/b2; echo >/tmp/b2/x; bind -bc /tmp/b2 /tmp/b1; cat /tmp/b1/x && echo bound
      """
    Then it prints
      """
      usage: bind [-b|-a|-c|-bc|-ac] new old
      usage: bind [-b|-a|-c|-bc|-ac] new old
      bind: /nonesuch: file does not exist: '/nonesuch'
      bind: /nonesuch: file does not exist: '/nonesuch'
      bind /tmp/f /dev: inconsistent mount

      usage: bind [-b|-a|-c|-bc|-ac] new old

      bound
      """

  @FOG_RC_RUN_090
  Scenario: rc reports a pipe it cannot make
    Given rc starts with all but two of its 5000 descriptors in use
    When rc runs the script
      """
      x=`{echo a}
      """
    Then it prints
      """
      /tmp/s:1: can't make pipe: no free file descriptors
      """

  @FOG_RC_RUN_091
  Scenario: eval, shift, flag, cd, wait, whatis, rfork and . pop their arguments
    When rc runs the script
      """
      rc -r -c 'eval ''x=1''; shift; flag z +; flag z -; cd /tmp; wait; whatis cd; rfork e; echo ''y=2'' >/tmp/dotf; . /tmp/dotf; echo $x $y'
      """
    Then it traces
      """
      *bootstrap* pid N cycle C 2 Xmark ()
      *bootstrap* pid N cycle C 3 Xword () ()
      *bootstrap* pid N cycle C 5 Xassign ('*') ()
      *bootstrap* pid N cycle C 6 Xmark
      *bootstrap* pid N cycle C 7 Xmark ()
      *bootstrap* pid N cycle C 8 Xword () ()
      *bootstrap* pid N cycle C 10 Xdol ('*') ()
      *bootstrap* pid N cycle C 11 Xword ()
      *bootstrap* pid N cycle C 13 Xword (/rc/lib/rcmain)
      *bootstrap* pid N cycle C 15 Xword (-bq /rc/lib/rcmain)
      *bootstrap* pid N cycle C 17 Xsimple (. -bq /rc/lib/rcmain)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:2 pid N cycle C 4 Xmark
      /rc/lib/rcmain:2 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:2 pid N cycle C 7 Xmark (0)
      /rc/lib/rcmain:2 pid N cycle C 8 Xmark () (0)
      /rc/lib/rcmain:2 pid N cycle C 9 Xword () () (0)
      /rc/lib/rcmain:2 pid N cycle C 11 Xcount (home) () (0)
      /rc/lib/rcmain:2 pid N cycle C 12 Xqw (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 13 Xmatch (1) (0)
      /rc/lib/rcmain:2 pid N cycle C 14 Xif
      /rc/lib/rcmain:2 pid N cycle C 24 Xsrcline
      /rc/lib/rcmain:3 pid N cycle C 26 Xmark
      /rc/lib/rcmain:3 pid N cycle C 27 Xword ()
      /rc/lib/rcmain:3 pid N cycle C 29 Xmark (0)
      /rc/lib/rcmain:3 pid N cycle C 30 Xmark () (0)
      /rc/lib/rcmain:3 pid N cycle C 31 Xword () () (0)
      /rc/lib/rcmain:3 pid N cycle C 33 Xcount (ifs) () (0)
      /rc/lib/rcmain:3 pid N cycle C 34 Xqw (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 35 Xmatch (1) (0)
      /rc/lib/rcmain:3 pid N cycle C 36 Xif
      /rc/lib/rcmain:3 pid N cycle C 50 Xsrcline
      /rc/lib/rcmain:5 pid N cycle C 52 Xmark
      /rc/lib/rcmain:5 pid N cycle C 53 Xmark ()
      /rc/lib/rcmain:5 pid N cycle C 54 Xword () ()
      /rc/lib/rcmain:5 pid N cycle C 56 Xcount (prompt) ()
      /rc/lib/rcmain:5 pid N cycle C 57 Xqw (2)
      /rc/lib/rcmain:5 pid N cycle C 58 Xjump (2)
      /rc/lib/rcmain:5 pid N cycle C 62 Xmark (2)
      /rc/lib/rcmain:5 pid N cycle C 63 Xsrcline () (2)
      /rc/lib/rcmain:6 pid N cycle C 65 Xword () (2)
      /rc/lib/rcmain:6 pid N cycle C 67 Xcase (0) (2)
      /rc/lib/rcmain:6 pid N cycle C 82 Xmark (2)
      /rc/lib/rcmain:6 pid N cycle C 83 Xsrcline () (2)
      /rc/lib/rcmain:8 pid N cycle C 85 Xword () (2)
      /rc/lib/rcmain:8 pid N cycle C 87 Xcase (1) (2)
      /rc/lib/rcmain:8 pid N cycle C 104 Xpopm (2)
      /rc/lib/rcmain:8 pid N cycle C 105 Xsrcline
      /rc/lib/rcmain:11 pid N cycle C 107 Xmark
      /rc/lib/rcmain:11 pid N cycle C 108 Xword ()
      /rc/lib/rcmain:11 pid N cycle C 110 Xmark ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 111 Xmark () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 112 Xword () () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 114 Xdol (rcname) () ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 115 Xqw (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 116 Xmatch (rc) ('\u0001?.out')
      /rc/lib/rcmain:11 pid N cycle C 117 Xif
      /rc/lib/rcmain:11 pid N cycle C 129 Xsrcline
      /rc/lib/rcmain:12 pid N cycle C 131 Xmark
      /rc/lib/rcmain:12 pid N cycle C 132 Xword ()
      /rc/lib/rcmain:12 pid N cycle C 134 Xword (p)
      /rc/lib/rcmain:12 pid N cycle C 136 Xsimple (flag p)
      /rc/lib/rcmain:12 pid N cycle C 137 Xif
      /rc/lib/rcmain:12 pid N cycle C 147 Xsrcline
      /rc/lib/rcmain:13 pid N cycle C 149 Xifnot
      /rc/lib/rcmain:13 pid N cycle C 151 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 153 Xmark
      /rc/lib/rcmain:14 pid N cycle C 154 Xword ()
      /rc/lib/rcmain:14 pid N cycle C 156 Xsimple (finit)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:14 pid N cycle C 4 Xmark
      /rc/lib/rcmain:14 pid N cycle C 5 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 6 Xword () ()
      /rc/lib/rcmain:14 pid N cycle C 8 Xmark ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 9 Xword () ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 11 Xconc ('/env/fn#') ('\u0001*') ()
      /rc/lib/rcmain:14 pid N cycle C 12 Xglob ('/env/fn#\u0001*')
      /rc/lib/rcmain:14 pid N cycle C 13 Xmark ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 14 Xmark () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 15 Xword () () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 17 Xlocal (i) () ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ('/env/fn#sigexit')
      /rc/lib/rcmain:14 pid N cycle C 20 Xmark ()
      /rc/lib/rcmain:14 pid N cycle C 21 Xmark () ()
      /rc/lib/rcmain:14 pid N cycle C 22 Xword () () ()
      /rc/lib/rcmain:14 pid N cycle C 24 Xdol (i) () ()
      /rc/lib/rcmain:14 pid N cycle C 25 Xword ('/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 27 Xword (-bq '/env/fn#sigexit') ()
      /rc/lib/rcmain:14 pid N cycle C 29 Xsimple (. -bq '/env/fn#sigexit') ()
      *rdcmds* pid N cycle C 2 Xrdcmds
      /env/fn#sigexit pid N cycle C 2 Xsrcline
      /env/fn#sigexit:1 pid N cycle C 4 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 30 Xjump ()
      /rc/lib/rcmain:14 pid N cycle C 18 Xfor ()
      /rc/lib/rcmain:14 pid N cycle C 32 Xunlocal
      /rc/lib/rcmain:14 pid N cycle C 33 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:14 pid N cycle C 157 Xsrcline
      /rc/lib/rcmain:15 pid N cycle C 159 Xmark
      /rc/lib/rcmain:15 pid N cycle C 160 Xword ()
      /rc/lib/rcmain:15 pid N cycle C 162 Xmark (0)
      /rc/lib/rcmain:15 pid N cycle C 163 Xmark () (0)
      /rc/lib/rcmain:15 pid N cycle C 164 Xword () () (0)
      /rc/lib/rcmain:15 pid N cycle C 166 Xcount (path) () (0)
      /rc/lib/rcmain:15 pid N cycle C 167 Xqw (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 168 Xmatch (2) (0)
      /rc/lib/rcmain:15 pid N cycle C 169 Xif
      /rc/lib/rcmain:15 pid N cycle C 181 Xsrcline
      /rc/lib/rcmain:17 pid N cycle C 183 Xmark
      /rc/lib/rcmain:17 pid N cycle C 184 Xword ()
      /rc/lib/rcmain:17 pid N cycle C 186 Xdelfn (sigexit)
      /rc/lib/rcmain:17 pid N cycle C 187 Xsrcline
      /rc/lib/rcmain:18 pid N cycle C 189 Xmark
      /rc/lib/rcmain:18 pid N cycle C 190 Xword ()
      /rc/lib/rcmain:18 pid N cycle C 192 Xmark (0)
      /rc/lib/rcmain:18 pid N cycle C 193 Xmark () (0)
      /rc/lib/rcmain:18 pid N cycle C 194 Xword () () (0)
      /rc/lib/rcmain:18 pid N cycle C 196 Xcount (cflag) () (0)
      /rc/lib/rcmain:18 pid N cycle C 197 Xqw (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 198 Xmatch (1) (0)
      /rc/lib/rcmain:18 pid N cycle C 199 Xbang
      /rc/lib/rcmain:18 pid N cycle C 200 Xif
      /rc/lib/rcmain:18 pid N cycle C 202 Xsrcline
      /rc/lib/rcmain:19 pid N cycle C 204 Xmark
      /rc/lib/rcmain:19 pid N cycle C 205 Xword ()
      /rc/lib/rcmain:19 pid N cycle C 207 Xword (l)
      /rc/lib/rcmain:19 pid N cycle C 209 Xsimple (flag l)
      /rc/lib/rcmain:19 pid N cycle C 210 Xif
      /rc/lib/rcmain:19 pid N cycle C 265 Xsrcline
      /rc/lib/rcmain:23 pid N cycle C 267 Xmark
      /rc/lib/rcmain:23 pid N cycle C 268 Xword ()
      /rc/lib/rcmain:23 pid N cycle C 270 Xmark ('')
      /rc/lib/rcmain:23 pid N cycle C 271 Xword () ('')
      /rc/lib/rcmain:23 pid N cycle C 273 Xassign (status) ('')
      /rc/lib/rcmain:23 pid N cycle C 274 Xsrcline
      /rc/lib/rcmain:24 pid N cycle C 276 Xmark
      /rc/lib/rcmain:24 pid N cycle C 277 Xmark ()
      /rc/lib/rcmain:24 pid N cycle C 278 Xword () ()
      /rc/lib/rcmain:24 pid N cycle C 280 Xdol (cflag) ()
      /rc/lib/rcmain:24 pid N cycle C 281 Xword ('eval ''x=1''; shift; flag z +; flag z -; cd /tmp; wait; whatis cd; rfork e; echo ''y=2'' >/tmp/dotf; . /tmp/dotf; echo $x $y')
      /rc/lib/rcmain:24 pid N cycle C 283 Xsimple (eval 'eval ''x=1''; shift; flag z +; flag z -; cd /tmp; wait; whatis cd; rfork e; echo ''y=2'' >/tmp/dotf; . /tmp/dotf; echo $x $y')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 7 Xword ('x=1')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 9 Xsimple (eval 'x=1')
      *rdcmds* pid N cycle C 2 Xrdcmds
      /rc/lib/rcmain:24 *eval*:1 *eval* pid N cycle C 2 Xsrcline
      /rc/lib/rcmain:24 *eval*:1 *eval*:1 pid N cycle C 4 Xmark
      /rc/lib/rcmain:24 *eval*:1 *eval*:1 pid N cycle C 5 Xword ()
      /rc/lib/rcmain:24 *eval*:1 *eval*:1 pid N cycle C 7 Xmark (1)
      /rc/lib/rcmain:24 *eval*:1 *eval*:1 pid N cycle C 8 Xword () (1)
      /rc/lib/rcmain:24 *eval*:1 *eval*:1 pid N cycle C 10 Xassign (x) (1)
      /rc/lib/rcmain:24 *eval*:1 *eval*:1 pid N cycle C 11 Xreturn
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 10 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 11 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 13 Xsimple (shift)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 14 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 15 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 17 Xword (+)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 19 Xword (z +)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 21 Xsimple (flag z +)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 22 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 23 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 25 Xword (-)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 27 Xword (z -)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 29 Xsimple (flag z -)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 30 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 31 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 33 Xword (/tmp)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 35 Xsimple (cd /tmp)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 36 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 37 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 39 Xsimple (wait)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 40 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 41 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 43 Xword (cd)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 45 Xsimple (whatis cd)
      builtin cd
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 46 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 47 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 49 Xword (e)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 51 Xsimple (rfork e)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 52 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 53 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 55 Xwrite (/tmp/dotf)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 57 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 58 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 60 Xword ('y=2')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 62 Xsimple (echo 'y=2')
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 63 Xpopredir
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 64 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 65 Xword ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 67 Xword (/tmp/dotf)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 69 Xsimple (. /tmp/dotf)
      *rdcmds* pid N cycle C 2 Xrdcmds
      /tmp/dotf pid N cycle C 2 Xsrcline
      /tmp/dotf:1 pid N cycle C 4 Xmark
      /tmp/dotf:1 pid N cycle C 5 Xword ()
      /tmp/dotf:1 pid N cycle C 7 Xmark (2)
      /tmp/dotf:1 pid N cycle C 8 Xword () (2)
      /tmp/dotf:1 pid N cycle C 10 Xassign (y) (2)
      /tmp/dotf:1 pid N cycle C 11 Xreturn
      *rdcmds* pid N cycle C 2 Xrdcmds
      *rdcmds* pid N cycle C 3 Xreturn
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 70 Xmark
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 71 Xmark ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 72 Xword () ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 74 Xdol (y) ()
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 75 Xmark (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 76 Xword () (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 78 Xdol (x) (2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 79 Xword (1 2)
      /rc/lib/rcmain:24 *eval*:1 pid N cycle C 81 Xsimple (echo 1 2)
      1 2
      """

  @FOG_RC_RUN_092
  Scenario: Builtins that succeed clear the status
    When rc runs the script
      """
      ~ a b; cd /tmp; echo $status
      ~ a b; shift; echo $status
      ~ a b; flag z +; echo $status
      ~ a b; flag z; echo $status
      ~ a b; rfork e; echo $status
      ~ a b; whatis cd; echo $status
      ~ a b; eval ''; echo $status
      whatis nonesuch; echo $status
      x=1; whatis x; echo $status
      """
    Then it prints
      """





      builtin cd

      no match
      not found
      x=1

      """

  @FOG_RC_RUN_093
  Scenario: shift takes a count of more than one digit
    When rc runs the script
      """
      fn f { shift 10; echo $* }; f 1 2 3 4 5 6 7 8 9 10 11
      """
    Then it prints
      """
      11
      """

  @FOG_RC_RUN_094
  Scenario: An exec'd command gets each of its redirections, closing what they opened
    When rc runs the script
      """
      echo one >/tmp/r1 >[2]/tmp/r2; echo two >[2]/tmp/r3 >/tmp/r4; cat /tmp/r1 /tmp/r4
      {echo x >[1=2]} >[2]/tmp/e; cat /tmp/e
      rc -c 'echo <{echo}' >/tmp/o; cat /tmp/o
      """
    Then it prints
      """
      one
      two
      x
      /fd/3
      """

  @FOG_RC_RUN_095
  Scenario: cd looks up names in $cdpath unless they start with ./ or ../, and prints where it went
    When rc runs the script
      """
      mkdir /tmp/c /tmp/c/.d /tmp/c/..d /tmp/c/x
      cdpath=/tmp/c
      cd /; cd .d
      cd /; cd ..d
      cd /; cd ./x
      cd /; cd ../x
      cd /; cd ...
      cdpath=('' /tmp)
      cd /; cd tmp
      """
    Then it prints
      """
      /tmp/c/.d
      /tmp/c/..d
      Can't cd ./x: file does not exist: './x'
      Can't cd ../x: file does not exist: '../x'
      Can't cd ...: file does not exist: '/tmp/c/...'
      """

  @FOG_RC_RUN_096
  Scenario: eval's text ends with a newline, so a comment ends with it
    When rc runs the script
      """
      eval 'echo a #comment'
      echo b
      """
    Then it prints
      """
      a
      b
      """

  @FOG_RC_RUN_097
  Scenario: . takes - alone as no flags
    When rc runs the script
      """
      echo 'echo dashed' >/tmp/d; . - /tmp/d
      """
    Then it prints
      """
      dashed
      """

  @FOG_RC_RUN_098
  Scenario: . may open its file on descriptor 0
    When rc runs the script
      """
      echo 'echo dotted' >/tmp/d; rc -c '. /tmp/d' <[0=]
      """
    Then it prints
      """
      dotted
      """

  @FOG_RC_RUN_099
  Scenario: . closes its file when it has read it
    When rc runs the script
      """
      echo >/tmp/empty; . /tmp/empty; echo <{echo}
      """
    Then it prints
      """
      /fd/4
      """

  @FOG_RC_RUN_100
  Scenario: . sets $0 and exports it
    When rc runs the script
      """
      echo 'rc -c ''echo $0''' >/tmp/d; . /tmp/d a b
      """
    Then it prints
      """
      /rc/lib/rcmain
      """

  @FOG_RC_RUN_101
  Scenario: flag with an empty letter or a long one
    When rc runs the script
      """
      flag ''; echo $status; flag ab +; echo $status
      """
    Then it prints
      """
      flag not set
      /tmp/s:1: Usage: flag [letter] [+-]
      """

  @FOG_RC_RUN_102
  Scenario: rfork without flags, or with e twice, gives rc its own environment
    When rc runs the script
      """
      x=old; rc -c 'rfork; x=new'; rc -c 'echo $x'
      rc -c 'rfork ee; x=new'; rc -c 'echo $x'
      """
    Then it prints
      """
      old
      old
      """

  @FOG_RC_RUN_103
  Scenario: An interactive rc reports . without a file
    When rc -i reads the script
      """
      .
      echo after
      """
    Then it prints, ending with a prompt
      """
      % /fd/0:1: Usage: . [-biq] file [arg ...]
      % after
      % 
      """

  @FOG_RC_RUN_104
  Scenario: Character classes compare code points of two, three and four bytes
    When rc runs the script
      """
      for(c in € ₭ ₟){ ~ $c [₠-€] && echo $c in }
      for(c in 😀 😂 😃){ ~ $c [😀-😂] && echo $c in }
      for(c in α ω ά){ ~ $c [ω-α] && echo $c in }
      ~ b [a-za-z] && echo twice in
      ~ '[' [ab] || echo bracket out
      ~ ã é || echo same lead byte
      ~ é é && echo same character
      ~ x€y x?y && echo one character
      """
    Then it prints
      """
      € in
      😀 in
      😂 in
      α in
      ω in
      twice in
      bracket out
      same lead byte
      same character
      one character
      """

  @FOG_RC_RUN_105
  Scenario: rc's deglob drops a literal GLOB byte from a word it globs, so the word no longer matches itself
    When rc runs the script, its \x escapes bytes
      """
      ~ \x01 \x01 || echo pair dropped
      ~ a\x01b a\x01b || echo inside dropped
      ~ a\x01b ab && echo leaving the bytes around it
      x=(/nonesuch/a\x01*b)
      ~ $x '/nonesuch/a'^\x01^'*b' && echo a later one kept
      """
    Then it prints
      """
      pair dropped
      inside dropped
      leaving the bytes around it
      a later one kept
      """

  @FOG_RC_RUN_106
  Scenario: Broken UTF-8 counts as single bytes and matches no class but its own
    When rc runs the script, its \x escapes bytes
      """
      ~ \xC3 ? && echo lone lead byte
      ~ \xC3\xA9\xA9 ?? && echo stray continuation
      ~ \xE2\x82 ? && echo cut three-byte sequence
      ~ \xF0\x9F\x98 ? && echo cut four-byte sequence
      ~ \xC3\xA9\xA9\xA9 ? || echo two characters
      ~ \xC3 [\xC3] && echo broken class member
      ~ \xC3 [\xC3-\xC3] && echo broken range
      ~ \xE2\x82 [\xE2\x82] && echo broken three-byte member
      ~ \xF0\x9F\x98 [\xF0\x9F\x98] && echo broken four-byte member
      """
    Then it prints
      """
      lone lead byte
      stray continuation
      cut three-byte sequence
      cut four-byte sequence
      two characters
      broken class member
      broken range
      broken three-byte member
      broken four-byte member
      """

  @FOG_RC_RUN_107
  Scenario: && skips its command when the status is false
    When rc runs the script
      """
      ~ a b && echo not this
      echo after
      """
    Then it prints
      """
      after
      """

  @FOG_RC_RUN_108
  Scenario: A command in the background shares rc's environment and ends where its code ends
    When rc runs the script
      """
      { y=fromjob; rc -c '' } &
      wait
      rc -c 'echo $y'
      echo once
      """
    Then it prints
      """
      fromjob
      once
      """

  @FOG_RC_RUN_109
  Scenario: A backquote's split may be a glob or a list, and its commands ignore -e
    When rc runs the script
      """
      x=`*{echo a*b*c}; echo $#x
      x=`(: ';'){echo 'a:b;c'}; echo $#x
      rc -e -c 'x=`{~ a b; echo y}; echo $x'
      """
    Then it prints
      """
      3
      3
      y
      """

  @FOG_RC_RUN_110
  Scenario: rc -e stops at a failing subshell, and while() loops after a failed status
    When rc runs the script
      """
      rc -e -c '@{~ a b}; echo not reached'
      ~ a b; @{ while() { echo looped; exit } }
      """
    Then it prints
      """
      looped
      """

  @FOG_RC_RUN_111
  Scenario: A for loop's variable name and a subscript are not globs
    When rc runs the script
      """
      for(i* in a) echo $'i*'
      cd /tmp; echo >1; a=(x y); echo $a(?)
      """
    Then it prints
      """
      a

      """

  @FOG_RC_RUN_112
  Scenario: <{} runs only its own command
    When rc runs the script
      """
      cat <{echo a}; echo after
      """
    Then it prints
      """
      a
      after
      """

  @FOG_RC_RUN_113
  Scenario: After a command and then an if on one line, the next line's if not does not follow it
    When rc runs the script
      """
      echo a; if(~ a b) echo b
      if not echo c
      """
    Then it prints
      """
      a
      /tmp/s:3: `if not' does not follow `if(...)'
      """

  @FOG_RC_RUN_114
  Scenario: Commands forked for &, @, a backquote or <{} end with their own code
    When rc runs the script
      """
      echo bg >/tmp/bg & echo fg; wait; cat /tmp/bg
      @{echo in}; echo after
      x=`{echo a}; echo $status st
      cat <{echo a}; wait; echo $status st
      """
    Then it prints
      """
      fg
      bg
      in
      after
       st
      a
       st
      """

  @FOG_RC_RUN_115
  Scenario: || skips its command when the status is true
    When rc runs the script
      """
      ~ a a || echo not this; echo after
      """
    Then it prints
      """
      after
      """

  @FOG_RC_RUN_116
  Scenario: rc -e stops at a failing simple command
    When rc runs the script
      """
      rc -e -c 'cat /nonesuch; echo not reached'
      """
    Then it prints
      """
      cat: can't open /nonesuch: file does not exist: '/nonesuch'
      """

  @FOG_RC_RUN_117
  Scenario: Names that would glob to files in the directory are not globbed
    When rc runs the script
      """
      mkdir /tmp/zglob; cd /tmp/zglob; echo >q; echo >zzfile; echo >ifile; echo >afile; echo >bfile; echo >cfile
      x=`*{echo q*y}; echo $x(1)
      fn zz* {echo star}; 'zz*'
      for(i* in a) echo $'i*'
      a*=1; echo $'a*'
      b*=2 whatis 'b*'
      switch(cx){case c*; echo matched}
      """
    Then it prints
      """
      q
      star
      a
      1
      b*=2
      matched
      """

  @FOG_RC_RUN_118
  Scenario: A switch whose body starts with a command that is not a case is missing its case
    When rc runs the script
      """
      switch(a){echo x; case a}
      echo not reached
      """
    Then it prints
      """
      /tmp/s:2: case missing in switch
      """

  @FOG_RC_RUN_119
  Scenario: The descriptors rc holds while it runs a script
    When rc runs the script
      """
      echo /fd/*
      x=`{echo /fd/*}; echo $x
      rc -c 'echo /fd/*'
      """
    Then it prints
      """
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl /fd/4 /fd/4ctl
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl /fd/4 /fd/4ctl /fd/5 /fd/5ctl
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl
      """

  @FOG_RC_RUN_120
  Scenario: Pipes and files are not left open in the commands rc starts
    When rc runs the script
      """
      rc -c 'echo /fd/*' | cat
      x=`{rc -c 'echo /fd/*'}; echo $x
      cat <{rc -c 'echo /fd/*'}
      rc -c 'echo /fd/*' >/tmp/fo; cat /tmp/fo
      cat <<EOF >/dev/null; rc -c 'echo /fd/*'
      x
      EOF
      x=1; rc -c 'rc -c ''echo /fd/*'''
      """
    Then it prints
      """
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl
      """

  @FOG_RC_RUN_121
  Scenario: A file and dups onto other descriptors all reach the file
    When rc runs the script
      """
      echo hi >[5=1] >/tmp/cl1; cat /tmp/cl1
      echo ho >/tmp/cl2 >[5=1]; cat /tmp/cl2
      echo hu >[5=1] >[6=1] >[7=1] >/tmp/cl3; cat /tmp/cl3
      """
    Then it prints
      """
      hi
      ho
      hu
      """

  @FOG_RC_RUN_122
  Scenario: A return in a subshell goes on in the caller, with its locals and redirections
    When rc runs the script
      """
      fn f { @{ return } }
      x=1 { f; echo x is $x } >/tmp/sr
      cat /tmp/sr
      """
    Then it prints
      """
      /tmp/s:1: return: file does not exist: './return'
      x is 1
      """

  @FOG_RC_RUN_123
  Scenario: A changed status is written to /env for the commands rc runs
    When rc runs the script
      """
      false
      s=`{cat /env/status}; ~ $s *false && echo false written
      true
      s=`{cat /env/status}; echo $#s
      """
    Then it prints
      """
      /tmp/s:1: false: file does not exist: './false'
      /tmp/s:3: true: file does not exist: './true'
      7
      """

  @FOG_RC_RUN_124
  Scenario: The arguments of a function, a dot file and shift are written to /env
    When rc runs the script
      """
      fn f { a=`{cat '/env/*'}; echo $a }
      f p q
      fn g { shift; a=`{cat '/env/*'}; echo $a }
      g p q r
      echo 'a=`{cat ''/env/*''}; echo $a; b=`{cat /env/0}; echo $b' >/tmp/dstar
      . /tmp/dstar u v
      """
    Then it prints
      """
      p q
      q r
      u v
      /tmp/dstar
      """

  @FOG_RC_RUN_125
  Scenario: A for loop's variable is written to /env each time round
    When rc runs the script
      """
      for(i in a b) rc -c 'echo $i'
      """
    Then it prints
      """
      a
      b
      """

  @FOG_RC_RUN_126
  Scenario: A variable or function another rc rewrote in the shared /env is not written back unless it changed
    When rc runs the script
      """
      x=1; cat /dev/null; rc -c 'x=2; cat /dev/null'; cat /dev/null; y=`{cat /env/x}; echo $y
      fn g {echo 1}; cat /dev/null; rc -c 'fn g {echo 2}; cat /dev/null'; cat /dev/null; rc -c g
      z=1; rc -c 'rc -c ''z=3; cat /dev/null''; cat /dev/null; y=`{cat /env/z}; echo $y'
      """
    Then it prints
      """
      2
      2
      3
      """

  @FOG_RC_RUN_127
  Scenario: A function is written to /env as its definition
    When rc runs the script
      """
      fn f {echo hi}; cat /dev/null; cat '/env/fn#f'
      """
    Then it prints
      """
      fn f {
      	echo hi
      }
      """

  @FOG_RC_RUN_128
  Scenario: An empty file and a function's file in /env are not read as variables
    When rc runs the script
      """
      echo -n >/env/zz; rc -c 'whatis zz; echo $#zz'
      fn ff {echo}; cat /dev/null; rc -c 'whatis ''fn#ff''; echo $status'
      """
    Then it prints
      """
      0
      not found
      """

  @FOG_RC_RUN_130
  Scenario: A here document tries 26 names for its file
    When rc runs the script
      """
      x=(0 1 2 3 4 5 6 7 8 9)
      for(i in $x) cat /dev/null
      rc -c 'switch($pid){
      case ?
      	r=00000000
      case ??
      	r=0000000
      case ???
      	r=000000
      case ????
      	r=00000
      case ?????
      	r=0000
      }
      for(c in 0 a b c d e f g h i j k l m n o p q r s t u v w x) echo >/tmp/here^$c^$r^$pid^AA
      cat <<EOF
      x
      EOF
      echo $status
      cat <<EOF
      y
      EOF
      '
      """
    Then it prints
      """
      /rc/lib/rcmain:24 *eval*:14: << can't get temp file: /tmp/hereN: 
      """

  @FOG_RC_RUN_131
  Scenario: Output longer than rc's buffer is written in pieces
    When rc runs the script
      """
      x=0123456789; x=$x^$x^$x^$x^$x^$x^$x^$x^$x^$x; x=$x^$x^$x^$x^$x^$x^$x^$x^$x^$x; x=$x^$x^$x^$x^$x^$x^$x^$x^$x^$x; x=$x^$x^$x^$x^$x
      whatis x >/tmp/big; y=`{cat /tmp/big}; echo $#y
      """
    Then it prints
      """
      1
      """

  @FOG_RC_RUN_132
  Scenario: A dup redirection takes effect for the command
    When rc runs the script
      """
      cat /nonesuch >/tmp/rd1 >[2=1]; echo one; cat /tmp/rd1
      cat /nonesuch >[2=1] >/tmp/rd2; echo two; cat /tmp/rd2
      """
    Then it prints
      """
      one
      cat: can't open /nonesuch: file does not exist: '/nonesuch'
      cat: can't open /nonesuch: file does not exist: '/nonesuch'
      two
      """

  @FOG_RC_RUN_133
  Scenario: whatis writes nothing on a closed descriptor
    When rc runs the script
      """
      x=1; whatis x >[1=]; echo after
      """
    Then it prints
      """
      after
      """

  @FOG_RC_RUN_134
  Scenario: A pipeline's left side writes into the pipe, and a reader that leaves early stops it
    When rc runs the script
      """
      echo a | {x=`{cat}; echo $#x}
      cat /dev/zero | echo x
      """
    Then it prints
      """
      1
      x
      """

  @FOG_RC_RUN_135
  Scenario: A backquote's command is waited for
    When rc runs the script
      """
      false; x=`{echo a}; ~ $status '' && echo collected
      """
    Then it prints
      """
      /tmp/s:1: false: file does not exist: './false'
      collected
      """

  @FOG_RC_RUN_136
  Scenario: wait waits for every child, or for the one named
    When rc runs the script
      """
      x=(0 1 2 3 4 5 6 7 8 9)
      {for(i in $x) for(j in $x) cat /dev/null; echo bg >/tmp/wb} &
      wait; cat /tmp/wb
      {for(i in $x) for(j in $x) cat /dev/null; echo bg2 >/tmp/wb2} &
      wait $apid; cat /tmp/wb2
      {for(i in $x) for(j in $x) cat /dev/null; exit slow} &
      s=$apid; true & f=$apid; wait $f; wait $s; ~ $status *slow && echo slow
      {for(i in $x) for(j in $x) cat /dev/null; exit slow2} &
      s=$apid; wait 0; wait $s; ~ $status *slow2 && echo slow2
      """
    Then it prints
      """
      bg
      bg2
      /tmp/s:7: true: file does not exist: './true'
      slow
      slow2
      """

  @FOG_RC_RUN_137
  Scenario: rc exits with an empty status when its status is true
    When rc runs the script
      """
      rc -c 'true | true'; ~ $status '' && echo empty
      """
    Then it prints
      """
      /rc/lib/rcmain:24 *eval*:1: true: file does not exist: './true'
      /rc/lib/rcmain:24 *eval*:1: true: file does not exist: './true'
      """

  @FOG_RC_RUN_138
  Scenario: whatis finds only executable files in $path
    When rc runs the script
      """
      cd /tmp; echo echo hi >ne; whatis ne; echo $status
      """
    Then it prints
      """
      not found
      """

  @FOG_RC_RUN_139
  Scenario: sigexit gets the arguments of the function that exits
    When rc runs the script
      """
      fn sigexit {echo bye $*}
      fn f { exit }
      f a b
      """
    Then it prints
      """
      bye a b
      """

  @FOG_RC_RUN_140
  Scenario: The last line of a file without a newline runs with its descriptor reused
    When rc runs the script
      """
      echo hi >/tmp/dn
      echo -n 'cat </tmp/dn' >/tmp/dna
      . /tmp/dna
      echo after
      """
    Then it prints
      """
      /tmp/dna:1: token EOF: syntax error
      after
      """

  @FOG_RC_RUN_141
  Scenario: Patterns at the end of a name, complemented, reversed and with three- and four-byte classes
    When rc runs the script
      """
      ~ a a? || echo no single
      ~ '~' [~a] && echo tilde
      ~ b [z-a] && echo reversed
      ~ € [‐-‿] || echo euro not punctuation
      ~ € [«-®] || echo euro not latin
      ~ € [𐀀-􏿿] || echo euro not astral
      ~ € [,] || echo euro not comma
      ~ € [₠-₿] && echo euro currency
      mkdir -p /tmp/gg/a /tmp/gg/b; echo >/tmp/gg/a/x; echo /tmp/gg/*/x
      cd /tmp/gg; echo */x; echo /tmp/g?
      """
    Then it prints
      """
      no single
      tilde
      reversed
      euro not punctuation
      euro not latin
      euro not astral
      euro not comma
      euro currency
      /tmp/gg/a/x
      a/x
      /tmp/gg
      """

  @FOG_RC_RUN_142
  Scenario: Subscripts and positions with several digits
    When rc runs the script
      """
      x=(1 2 3 4 5 6 7 8 9 10 11 12)
      echo $x(11) $x(10-12)
      echo $x(11-)
      echo $x(2-20)
      echo $x(2-11)
      fn f { echo $12 $11; cat <<EOF
      $12 $1a $0 $2
      EOF
      }
      f a b c d e f g h i j k l
      """
    Then it prints
      """
      11 10 11 12
      11 12
      2 3 4 5 6 7 8 9 10 11 12
      2 3 4 5 6 7 8 9 10 11
      l k
      l  /tmp/s b
      """

  @FOG_RC_RUN_143
  Scenario: Concatenating empty lists
    When rc runs the script
      """
      x=(); echo $x^$x end
      echo a^$x end
      echo not reached
      """
    Then it prints
      """
      end
      /tmp/s:2: null list in concatenation
      """

  @FOG_RC_RUN_144
  Scenario: A pipeline's status after status was emptied
    When rc runs the script
      """
      status=(); echo a | cat; echo $#status
      """
    Then it prints
      """
      a
      1
      """

  @FOG_RC_RUN_145
  Scenario: A here document cut off at the end of a file
    When rc runs the script
      """
      echo -n 'cat <<EOF
      a$' >/tmp/he
      . /tmp/he
      echo after
      """
    Then it prints
      """
      aafter
      """

  @FOG_RC_RUN_146
  Scenario: rfork keeps the redirections waiting for a command
    When rc runs the script
      """
      {rfork n; echo hi} >/tmp/rf; cat /tmp/rf
      """
    Then it prints
      """
      hi
      """

  @FOG_RC_RUN_147
  Scenario: A syntax error in eval sets the status
    When rc runs the script
      """
      eval 'echo ('; ~ $status '' || echo failed
      """
    Then it prints
      """
      /tmp/s:1 *eval*:2: syntax error
      failed
      """

  @FOG_RC_RUN_148
  Scenario: A here document's file is removed when it is closed
    When rc runs the script
      """
      cat <<EOF
      hi
      EOF
      echo /tmp/here*
      """
    Then it prints
      """
      hi
      /tmp/here*
      """

  @FOG_RC_RUN_149
  Scenario: The last command of a forked child is exec'd in place of it
    When rc runs the script
      """
      {rc -c 'echo $pid' >/tmp/p1} &
      a=$apid; wait; ~ `{cat /tmp/p1} $a && echo in place
      {if(false) x=1; rc -c 'echo $pid' >/tmp/p2; if not {}} &
      a=$apid; wait; ~ `{cat /tmp/p2} $a && echo in place too
      {if(false) x=1; rc -c 'echo $pid' >/tmp/p3; if not echo not} &
      a=$apid; wait; ~ `{cat /tmp/p3} $a || echo forked
      """
    Then it prints
      """
      in place
      /tmp/s:4: `if not' does not follow `if(...)'
      """

  @FOG_RC_RUN_150
  Scenario: A backquote's words go before the arguments after it
    When rc runs the script
      """
      echo `{echo a} y
      x=`{echo a}; rc -c 'echo /fd/*'
      """
    Then it prints
      """
      a y
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl
      """

  @FOG_RC_RUN_151
  Scenario: shift and rfork pop their arguments after a usage message
    When rc runs the script
      """
      for(i in a b) {echo $i; shift 1 2 >[2]/dev/null}
      for(i in c d) {echo $i; rfork x >[2]/dev/null}
      """
    Then it prints
      """
      a
      Usage: shift [n]
      b
      Usage: shift [n]
      c
      Usage: rfork [fnesFNEm]
      d
      Usage: rfork [fnesFNEm]
      """

  @FOG_RC_RUN_152
  Scenario: cd with no argument goes to $home, and $cdpath names only the directories it adds
    When rc runs the script
      """
      cd; ~ $status '' && echo home
      cdpath=(. /); cd tmp
      cd /; cdpath=(/); cd tmp
      """
    Then it prints
      """
      home
      /tmp
      """

  @FOG_RC_RUN_153
  Scenario: A dot file's last line runs with its descriptor closed behind it
    When rc runs the script
      """
      echo hi >/tmp/dn
      echo 'cat </tmp/dn' >/tmp/dnb
      . /tmp/dnb
      echo after
      """
    Then it prints
      """
      hi
      after
      """

  @FOG_RC_RUN_154
  Scenario: rfork F before redirections sends the output where 9front does
    When rc runs the script
      """
      @{rfork F; echo hi >/tmp/rf1 >[2]/tmp/rf2 >[3]/tmp/rf3 >[4]/tmp/rf4 >[5]/tmp/rf5}
      for(f in /tmp/rf?) echo $f `{cat $f}
      @{rfork F; echo ho >[5]/tmp/rg5 >[4]/tmp/rg4 >[3]/tmp/rg3 >[2]/tmp/rg2 >/tmp/rg1}
      for(f in /tmp/rg?) echo $f `{cat $f}
      """
    Then it prints
      """
      /tmp/rf1 hi
      /tmp/rf2
      /tmp/rf3
      /tmp/rf4
      /tmp/rf5
      /tmp/rg1 ho
      /tmp/rg2
      /tmp/rg3
      /tmp/rg4
      /tmp/rg5
      """

  @FOG_RC_RUN_155
  Scenario: rc -m reads another file in place of rcmain, and -c's arguments are $*
    When rc runs the script
      """
      echo 'echo main $*' >/tmp/m1; rc -m /tmp/m1 a b
      rc -c 'echo $*' a b
      rc -m
      ~ $status *'bad flags' && echo bad flags
      rc -
      ~ $status *error && echo error
      """
    Then it prints
      """
      main a b
      a b
      Flag -m: too few arguments
      Usage: rc [-srdiIlxebpvV] [-c arg] [-m command] [file [arg ...]]
      bad flags
      /rc/lib/rcmain:38: Usage: . [-biq] file [arg ...]
      error
      """

  @FOG_RC_RUN_156
  Scenario: A dot file run last in a child gets the descriptors of the files before it
    When rc runs the script
      """
      echo hi >/tmp/dn
      echo 'cat </tmp/dn' >/tmp/dnc
      @{. /tmp/dnc}
      x=1 @{eval 'cat </tmp/dn'}
      """
    Then it prints
      """
      hi
      hi
      """

  @FOG_RC_RUN_157
  Scenario: >{} gives a command's input as a file to write
    When rc runs the script
      """
      x=`{@{echo hi > >{cat}}}; echo $x
      x=`{@{echo ho >>{cat}}}; echo $x
      """
    Then it prints
      """
      hi
      ho /fd/6
      """

  @FOG_RC_RUN_158
  Scenario: A byte that does not continue a UTF-8 sequence is a character of its own, and a broken sequence matches another broken one in a class
    When rc runs the script, its \x escapes bytes
      """
      ~ a\x80 a? && echo stray after ascii
      ~ \xE2\x82\xAC\x80 ?? && echo stray after three bytes
      ~ \xC2 [\xE2\x82] && echo cut two bytes match cut three
      ~ \xE2\x82 [\xC2] && echo cut three bytes match cut two
      ~ \xF0\x9F [\xC2] && echo cut four bytes match cut two
      ~ \x80\x80\x80\x80 [\xC2] && echo a continuation byte leads nothing
      """
    Then it prints
      """
      stray after ascii
      stray after three bytes
      cut two bytes match cut three
      cut three bytes match cut two
      cut four bytes match cut two
      a continuation byte leads nothing
      """

  @FOG_RC_RUN_159
  Scenario: A class compares four-byte sequences by their code points
    When rc runs the script, its \x escapes bytes
      """
      ~ \xF0\x9F\x98\x80 [a-\xEF\xBF\xBF] || echo above the BMP
      ~ \xF1\x80\x80\x80 [\xF0\x9F\x98\x80-\xF3\xB0\x80\x80] && echo the lead byte counts
      ~ \xF1\x90\x80\x80 [\xF1\x80\x80\x81-\xF2\x80\x80\x82] && echo the second byte counts
      ~ \xF1\x80\x90\x80 [\xF1\x80\x80\x81-\xF2\x80\x80\x82] && echo the third byte counts
      """
    Then it prints
      """
      above the BMP
      the lead byte counts
      the second byte counts
      the third byte counts
      """

  @FOG_RC_RUN_160
  Scenario: A here document copies the bytes after one from 0xA0 to 0xF7 without looking for $
    When rc runs the script, its \x escapes bytes
      """
      x=X
      cat <<EOF >/tmp/hb
      \x9F$x
      \xA0$x
      \xF5$x
      \xF6a$x
      \xF7a$x
      \xF8$x
      a\xF6
      EOF
      h=`{cat /tmp/hb}
      ~ $h(1) \x9FX && echo 9F substitutes
      ~ $h(2) '\xA0$x' && echo A0 copies one
      ~ $h(3) '\xF5$x' && echo F5 copies one
      ~ $h(4) '\xF6a$x' && echo F6 copies two
      ~ $h(5) '\xF7a$x' && echo F7 copies two
      ~ $h(6) \xF8X && echo F8 substitutes
      ~ $h(7) a\xF6 && echo F6 at the end
      """
    Then it prints
      """
      9F substitutes
      A0 copies one
      F5 copies one
      F6 copies two
      F7 copies two
      F8 substitutes
      F6 at the end
      """

  @FOG_RC_RUN_161
  Scenario: rc reports a pipeline it cannot make a pipe for
    Given rc starts with all but two of its 5000 descriptors in use
    When rc runs the script
      """
      echo a | cat
      """
    Then it prints
      """
      /tmp/s:1: can't get pipe: no free file descriptors
      """

  @FOG_RC_RUN_162
  Scenario: rc reports a <{} it cannot make a pipe for
    Given rc starts with all but two of its 5000 descriptors in use
    When rc runs the script
      """
      cat <{echo a}
      """
    Then it prints
      """
      /tmp/s:1: can't get pipe: no free file descriptors
      """

  @FOG_RC_RUN_163
  Scenario: Interactive rc goes on after a pipe it cannot make
    Given rc starts with all but two of its 5000 descriptors in use
    When rc -i reads the script
      """
      x=`{echo a}
      echo a | cat
      cat <{echo a}
      y=after; whatis y
      """
    Then it prints, ending with a prompt
      """
      % /fd/0:1: can't make pipe: no free file descriptors
      % /fd/0:2: can't get pipe: no free file descriptors
      % /fd/0:3: can't get pipe: no free file descriptors
      % y=after
      % 
      """

  @FOG_RC_RUN_164
  Scenario: rc reports each variable it cannot write to /env when its redirection took the last descriptor
    Given rc starts with all but two of its 5000 descriptors in use
    When rc runs the script
      """
      x=1
      echo hi >/tmp/q
      echo hi
      """
    Then it prints
      """
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      hi
      """

  @FOG_RC_RUN_165
  Scenario: rc reports an /env it cannot open
    Given rc starts with all of its 5000 descriptors in use
    When rc runs the script
      """
      echo hi
      """
    Then it prints
      """
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      /bin/rc: can't open: no free file descriptors
      """

  @FOG_RC_RUN_166
  Scenario: Here files are named for the shell's pid and a serial number
    When rc runs the script
      """
      x=(0 1 2 3 4 5 6 7 8 9)
      for(i in $x) cat /dev/null
      rc -c 'x=(0 1 2 3 4 5 6 7 8 9)
      for(i in $x $x 0 1 2 3 4 5 6 7) cat >/dev/null <<EOF
      x
      EOF
      {n=/tmp/here*^$pid^??; echo $#n; ~ $n /tmp/here??????????BC && echo ten; ~ $n /tmp/here*^$pid^BC && echo pid; ~ $n /tmp/here*BC && echo bc; ~ $n /tmp/here*C && echo c; ~ $n /tmp/here*B? && echo b} <<EOF
      y
      EOF
      '
      """
    Then it prints
      """
      1
      ten
      pid
      bc
      c
      b
      """

  @FOG_RC_RUN_167
  Scenario: $#n counts an argument that is there, and $1a is a variable
    When rc runs the script
      """
      fn g { echo $#2 $#3 $#1a; echo $1a $#0 }
      g a b
      """
    Then it prints
      """
      1 0 0
      1
      """

  @FOG_RC_RUN_168
  Scenario: cd . and cd .. are not looked for in $cdpath
    When rc runs the script
      """
      cdpath=(/tmp)
      cd /tmp; cd .; cd ..; echo ok
      """
    Then it prints
      """
      ok
      """

  @FOG_RC_RUN_169
  Scenario: A variable's /env file keeps a name that fits in 127 bytes with /env/ whole and cuts a longer one
    When rc runs the script
      """
      qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq=1
      rrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrr=2
      cat /dev/null
      x=(/env/q*); echo $#x
      ~ $x /env/qqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqq && echo whole
      for(i in /env/r*) echo $i
      """
    Then it prints
      """
      1
      whole
      /env/rcname
      /env/rrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrrr
      """

  @FOG_RC_RUN_170
  Scenario: A <> redirection that cannot open names itself
    When rc runs the script
      """
      cat <>/nonesuch/f
      """
    Then it prints
      """
      /tmp/s:1: <> can't open: /nonesuch/f: file does not exist: '/nonesuch'
      """

  @FOG_RC_RUN_171
  Scenario: An error sets the status error
    When rc runs the script
      """
      @{x=(a b); echo >$x}
      ~ $status *error && echo error
      """
    Then it prints
      """
      /tmp/s:1: > requires singleton
      error
      """

  @FOG_RC_RUN_172
  Scenario: A pipeline's status keeps a left side that finished first
    When rc runs the script
      """
      {exit left} | {cat; cat /dev/null}
      ~ $status *left^'|' && echo left first
      """
    Then it prints
      """
      left first
      """

  @FOG_RC_RUN_173
  Scenario: -I keeps rc from being interactive even with -i
    When rc runs the script
      """
      echo echo hi | rc -Ii
      """
    Then it prints
      """
      hi
      """

  @FOG_RC_RUN_174
  Scenario: The second word of $prompt prompts for more of a command, and a tab when there is none
    When rc -i reads the script
      """
      prompt=('$ ' '>> ')
      {echo a
      echo b}
      prompt=('# ')
      {echo c
      }
      """
    Then it prints, ending with a prompt
      """
      % $ >> a
      b
      $ # 	c
      # 
      """

  @FOG_RC_RUN_175
  Scenario: A login shell, whose argv[0] starts with -, tests for the profiles rcmain reads
    Given rc is started as a login shell
    When rc -i reads the script
      """
      echo hi
      """
    Then it prints, ending with a prompt
      """
      % hi
      % 
      """

  @FOG_RC_RUN_175
  Scenario: A login shell reads the profile in its home's lib
    Given rc is started as a login shell
    And "/lib/profile" holds the line "echo profile read"
    When rc -i reads the script
      """
      echo hi
      """
    Then it prints, ending with a prompt
      """
      profile read
      % hi
      % 
      """

  @FOG_RC_RUN_176
  Scenario: Case patterns made by concatenation or in parentheses are not globbed
    When rc runs the script
      """
      mkdir /tmp/cpg; cd /tmp/cpg; echo >cfile
      x=c
      switch(cx){case $x^*; echo concatenation matched}
      switch(cx){case (c*); echo parenthesized matched}
      """
    Then it prints
      """
      concatenation matched
      parenthesized matched
      """

  @FOG_RC_RUN_178
  Scenario: A function's return marks $* to be written to /env again
    When rc runs the script
      """
      *=(p q); cat /dev/null
      rc -c 'cat /dev/null'
      fn f {}; f; cat /dev/null
      x=`{cat '/env/*'}; echo $#x
      """
    Then it prints
      """
      2
      """

  @FOG_RC_RUN_179
  Scenario: A dup onto a descriptor no file is opened on leaves the file open on 1
    When rc runs the script
      """
      rc -c 'echo /fd/*' >[5=1] >/tmp/cl4; cat /tmp/cl4
      """
    Then it prints
      """
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl /fd/5 /fd/5ctl
      """

  @FOG_RC_RUN_181
  Scenario: A redirection or here document that fails ends a subshell with its error
    When rc runs the script
      """
      @{cat </nonesuch}; ~ $status *sys:* || echo no crash
      """
    Then it prints
      """
      /tmp/s:1: < can't open: /nonesuch: file does not exist: '/nonesuch'
      no crash
      """

  @FOG_RC_RUN_184
  Scenario: rfork n leaves the redirection for the next command, which writes the file
    When rc runs the script
      """
      {rfork n; echo hi} >/tmp/rf; echo then; cat /tmp/rf
      """
    Then it prints
      """
      then
      hi
      """

  @FOG_RC_RUN_185
  Scenario: rfork F leaves a command the descriptors its redirections leave, as in 9front
    When rc runs the script
      """
      @{rfork F; rc -c 'echo /fd/*' >/tmp/rh1 >[2]/tmp/rh2 >[3]/tmp/rh3 >[4]/tmp/rh4 >[5]/tmp/rh5}
      for(f in /tmp/rh?) echo $f `{cat $f}
      @{rfork F; rc -c 'echo /fd/*' >[5]/tmp/ri5 >[4]/tmp/ri4 >[3]/tmp/ri3 >[2]/tmp/ri2 >/tmp/ri1}
      for(f in /tmp/ri?) echo $f `{cat $f}
      """
    Then it prints
      """
      /tmp/rh1 /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl /fd/4 /fd/4ctl /fd/5 /fd/5ctl
      /tmp/rh2
      /tmp/rh3
      /tmp/rh4
      /tmp/rh5
      /tmp/ri1 /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl /fd/4 /fd/4ctl /fd/5 /fd/5ctl
      /tmp/ri2
      /tmp/ri3
      /tmp/ri4
      /tmp/ri5
      """

  @FOG_RC_RUN_186
  Scenario: rc exits with an empty status for a true status of 0
    When rc runs the script
      """
      rc -c 'status=0'; ~ $status '' && echo empty
      """
    Then it prints
      """
      empty
      """

  @FOG_RC_RUN_188
  Scenario: A variable read from /env is not written back until it changes
    When rc runs the script
      """
      z=1; rc -c 'cd . >/env/z; y=`{cat /env/z}; echo $#y'
      """
    Then it prints
      """
      0
      """

  @FOG_RC_RUN_189
  Scenario: rc -s prints a false status before reading the next command
    When rc runs the script
      """
      rc -s -c 'status=bad
      y=1; whatis y'
      """
    Then it prints
      """
      status='flag not set'
      status='flag not set'
      y=1
      """

  @FOG_RC_RUN_190
  Scenario: A dot file's last line, read to its end, runs with the file's descriptor reused
    When rc runs the script
      """
      echo hi >/tmp/dn
      echo '{cat </tmp/dn}' >/tmp/dnd
      . /tmp/dnd
      echo after
      """
    Then it prints
      """
      hi
      after
      """

  @FOG_RC_RUN_191
  Scenario: An error in an interactive shell's backquote leaves the child reading commands as well
    When rc -i reads the script
      """
      x=`{cat </nonesuch}
      echo after
      """
    Then it prints, ending with a prompt
      """
      % /fd/0:1: < can't open: /nonesuch: file does not exist: '/nonesuch'
      % after
      % % after
      % 
      """

  @FOG_RC_RUN_192
  Scenario: A pipeline whose right side leaves no status keeps the left side's alone
    When rc runs the script
      """
      status=(); {exit bad} | x=1; ~ $status *bad && echo bad alone
      """
    Then it prints
      """
      bad alone
      """

  @FOG_RC_RUN_193
  Scenario: A pipeline's status keeps a left side that finished last
    When rc runs the script
      """
      {cat /dev/null; cat /dev/null; exit bad} | ~ a a; ~ $status *bad^'|' && echo left last
      """
    Then it prints
      """
      left last
      """

  @FOG_RC_RUN_194
  Scenario: . looks for a file in $path
    When rc runs the script
      """
      mkdir /tmp/pd; echo 'x=found; whatis x' >/tmp/pd/dotx; path=(/tmp/pd); . dotx
      """
    Then it prints
      """
      x=found
      """

  @FOG_RC_RUN_195
  Scenario: wait for a child already waited for returns at once
    When rc runs the script
      """
      x=(0 1 2 3 4 5 6 7 8 9)
      {for(i in $x) for(j in $x) cat /dev/null; exit slow} &
      s=$apid; {exit} & t=$apid; wait $t; wait $t; wait $s; ~ $status *slow && echo slow
      """
    Then it prints
      """
      slow
      """

  @FOG_RC_RUN_197
  Scenario: The child left reading commands after an error in a backquote has the shell's locals
    When rc -i reads the script
      """
      x=`{cat </nonesuch}
      echo $0
      """
    Then it prints, ending with a prompt
      """
      % /fd/0:1: < can't open: /nonesuch: file does not exist: '/nonesuch'
      % /fd/0
      % % /fd/0
      % 
      """

  @FOG_RC_RUN_198
  Scenario: A dot file read to its end by its last line runs that line with the file's descriptor reused
    When rc runs the script
      """
      echo hi >/tmp/dn
      echo 'if(~ a b) x=1
      if not {cat </tmp/dn}' >/tmp/dne
      . /tmp/dne
      echo after
      """
    Then it prints
      """
      hi
      after
      """

  @FOG_RC_RUN_201
  Scenario: The child left reading commands after an error in a backquote shares the shell's locals
    When rc -i reads the script
      """
      x=`{*=(a b); cat </nonesuch}
      echo $*
      """
    Then it prints, ending with a prompt
      """
      % /fd/0:1: < can't open: /nonesuch: file does not exist: '/nonesuch'
      % a b
      % % 
      % 
      """

  @FOG_RC_RUN_202
  Scenario: rfork F forgets a dup waiting for a command
    When rc runs the script
      """
      echo 'rc -c ''echo /fd/*'' >/tmp/rfo' >/tmp/rfd
      @{rfork F; . /tmp/rfd} >[5=0]
      cat /tmp/rfo
      """
    Then it prints
      """
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl
      """

  @FOG_RC_RUN_203
  Scenario: A here document with no file for it ends a shell with its error, not a crash
    When rc runs the script
      """
      x=(0 1 2 3 4 5 6 7 8 9)
      for(i in $x) cat /dev/null
      rc -c 'switch($pid){
      case ?
      	r=00000000
      case ??
      	r=0000000
      case ???
      	r=000000
      case ????
      	r=00000
      case ?????
      	r=0000
      }
      for(c in 0 a b c d e f g h i j k l m n o p q r s t u v w x) echo >/tmp/here^$c^$r^$pid^AA
      cat <<EOF
      x
      EOF
      '
      ~ $status *sys:* || echo no crash
      """
    Then it prints
      """
      /rc/lib/rcmain:24 *eval*:14: << can't get temp file: /tmp/hereN: 
      no crash
      """

  @FOG_RC_RUN_204
  Scenario: rc skips a file in /env it has no descriptor to read
    Given "/env/x" holds "1"
    And rc starts with all but one of its 5000 descriptors in use
    When rc runs the script
      """
      whatis x; whatis status
      """
    Then it prints
      """
      status=''
      """

  @FOG_RC_RUN_205
  Scenario: A dup onto the descriptor rc opened a file on leaves the file alone, as in 9front
    When rc runs the script
      """
      rc -c 'echo /fd/*' >[4=1] >/tmp/cl6; echo /fd/*; cat /tmp/cl6
      """
    Then it prints
      """
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl /fd/4 /fd/4ctl
      /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl /fd/4 /fd/4ctl
      """

  @FOG_RC_RUN_206
  Scenario: An interactive shell goes on after a here document with no file for it
    When rc -i reads the script
      """
      switch($pid){
      case ?
      	r=00000000
      case ??
      	r=0000000
      case ???
      	r=000000
      case ????
      	r=00000
      case ?????
      	r=0000
      }
      for(c in 0 a b c d e f g h i j k l m n o p q r s t u v w x) echo >/tmp/here^$c^$r^$pid^AA
      cat <<EOF
      x
      EOF
      y=after; whatis y
      """
    Then it prints, ending with a prompt
      """
      % 											% % 		/fd/0:14: << can't get temp file: /tmp/hereN: file does not exist: '/env/fn#*'
      % y=after
      % 
      """

  @FOG_RC_RUN_207
  Scenario: bind's flags, repeated or combined, and its errors
    When rc runs the script
      """
      mkdir /tmp/ba /tmp/bb; echo >/tmp/ba/a; echo >/tmp/bb/b
      @{rfork n; bind -aa /tmp/bb /tmp/ba; echo /tmp/ba/*}
      @{rfork n; bind -bb /tmp/bb /tmp/ba; echo /tmp/ba/*}
      @{rfork n; bind -bcc /tmp/bb /tmp/ba; echo >/tmp/ba/c; echo /tmp/bb/*}
      @{rfork n; bind -bc /tmp/bb /tmp/ba; echo >/tmp/ba/d; echo /tmp/bb/*}
      @{rfork n; bind /tmp/bb /tmp/ba; ~ $status '' && echo bound; echo /tmp/ba/*}
      bind -q /nonesuch /tmp/ba; ~ $status '' && echo quiet
      bind /nonesuch /tmp/ba; ~ $status *bind && echo failed
      bind /tmp/ba /nonesuch
      bind /tmp/ba/a /tmp/ba; ~ $status *bind && echo inconsistent
      bind -ab /tmp/bb /tmp/ba; ~ $status *usage && echo usage
      bind -x a b
      bind a; ~ $status *usage && echo usage too
      """
    Then it prints
      """
      /tmp/ba/a /tmp/ba/b
      /tmp/ba/a /tmp/ba/b
      /tmp/bb/b /tmp/bb/c
      /tmp/bb/b /tmp/bb/c /tmp/bb/d
      bound
      /tmp/ba/b /tmp/ba/c /tmp/ba/d
      quiet
      bind: /nonesuch: file does not exist: '/nonesuch'
      failed
      bind: /nonesuch: file does not exist: '/nonesuch'
      bind /tmp/ba/a /tmp/ba: inconsistent mount
      inconsistent
      usage: bind [-b|-a|-c|-bc|-ac] new old
      usage
      usage: bind [-b|-a|-c|-bc|-ac] new old
      usage: bind [-b|-a|-c|-bc|-ac] new old
      usage too
      """

  @FOG_RC_RUN_208
  Scenario: mkdir's modes, flags, -- and errors
    When rc runs the script
      """
      mkdir /tmp/mk; cd /tmp/mk
      mkdir -m 1777 m1; mkdir -m 1000 m2; mkdir -m 777 m3; mkdir -m 77x m4; mkdir -m77 m5
      mkdir -m -1 m6; mkdir -m +7 m7; mkdir -m ' 7' m8; mkdir -m 77777777777777 m9; mkdir -m -77777777777777 ma
      mkdir -m; ~ $status *usage && echo usage
      echo *
      mkdir -; mkdir -- -x; mkdir -p -- -y/z; echo *
      mkdir e1 e1 e2; ~ $status *error && echo error
      mkdir -p e1 e3/f/g; ~ $status '' && echo made; echo e3/*/*
      mkdir -x
      mkdir
      """
    Then it prints
      """
      usage: mkdir [-p] [-m mode] dir...
      usage: mkdir [-p] [-m mode] dir...
      usage: mkdir [-p] [-m mode] dir...
      usage: mkdir [-p] [-m mode] dir...
      usage: mkdir [-p] [-m mode] dir...
      usage: mkdir [-p] [-m mode] dir...
      usage
      m3 m4 m5 m7 m8
      - -x -y m3 m4 m5 m7 m8
      mkdir: e1 already exists
      error
      made
      e3/f/g
      usage: mkdir [-p] [-m mode] dir...
      """

  @FOG_RC_RUN_209
  Scenario: cat's files, closed as it goes, and its errors
    When rc runs the script
      """
      echo hi >/tmp/cx
      cat /tmp/cx /fd/3
      cat /nonesuch; ~ $status *'can''t open'* && echo open status
      cat >[0]/tmp/cw; ~ $status *'error reading'* && echo read status
      cat /tmp/cx <[1]/tmp/cx; ~ $status *'write error'* && echo write status
      cat </tmp/cx
      """
    Then it prints
      """
      hi
      cat: can't open /fd/3: file does not exist: '/fd/3'
      cat: can't open /nonesuch: file does not exist: '/nonesuch'
      open status
      cat: error reading <stdin>: inappropriate use of fd
      read status
      cat: write error copying /tmp/cx: inappropriate use of fd
      write status
      hi
      """

  @FOG_RC_RUN_210
  Scenario: echo -n and echo's write error
    When rc runs the script
      """
      echo -n a; echo -n; echo b
      echo hi >/tmp/ex; echo hi <[1]/tmp/ex; ~ $status *'write error' && echo echo status
      """
    Then it prints
      """
      ab
      echo: write error: inappropriate use of fd
      echo status
      """

  @FOG_RC_RUN_211
  Scenario: mkdir reports a directory it cannot create and fails
    When rc runs the script
      """
      echo >/tmp/mf
      mkdir /tmp/mf/x; ~ $status *error && echo create error
      mkdir -p /tmp/mf/y/z; ~ $status *error && echo path error
      mkdir -p /tmp/mg/y; ~ $status '' && echo made
      """
    Then it prints
      """
      mkdir: can't create /tmp/mf/x: create in non-directory: '/tmp/mf/x'
      create error
      mkdir: can't create /tmp/mf/y: create in non-directory: '/tmp/mf/y'
      path error
      made
      """

  @FOG_RC_RUN_212
  Scenario: rc writes nothing for an empty buffer, so a backquote reading its errors reads on
    When rc runs the script
      """
      x=`{rc -c 'cat /dev/null; echo after' >[2=1]}; echo $x
      """
    Then it prints
      """
      after
      """

  @FOG_RC_RUN_213
  Scenario: A note runs the function of its trap once the command it interrupted is done, and rc goes on
    When rc runs the script
      """
      fn sighup { echo caught hangup }
      echo -n hangup >/proc/$pid/note
      echo after
      """
    Then it prints
      """
      caught hangup
      after
      """

  @FOG_RC_RUN_213
  Scenario: A note a builtin's own output posts waits for the builtin to end before its trap runs
    When rc runs the script
      """
      fn sighup { echo caught hangup }
      hangup=1
      whatis hangup >/proc/$pid/note
      echo after
      """
    Then it prints
      """
      caught hangup
      after
      """

  @FOG_RC_RUN_213
  Scenario Outline: Each note rc traps runs the function named for it
    When rc runs the script
      """
      fn <function> { echo caught <function> }
      echo -n '<note>' >/proc/$pid/note
      echo after
      """
    Then it prints
      """
      caught <function>
      after
      """

    Examples:
      | note            | function |
      | quit            | sigquit  |
      | alarm           | sigalrm  |
      | kill            | sigkill  |
      | sys: fp: divide | sigfpe   |
      | term            | sigterm  |

  @FOG_RC_RUN_213
  Scenario: A trap's function is given the shell's arguments
    When rc runs the script
      """
      fn sighup { echo caught with $* }
      *=(a b)
      echo -n hangup >/proc/$pid/note
      """
    Then it prints
      """
      caught with a b
      """

  @FOG_RC_RUN_213
  Scenario: An exit note runs sigexit, which rc runs again as it exits
    When rc runs the script
      """
      fn sigexit { echo caught sigexit }
      echo -n exit >/proc/$pid/note
      echo after
      """
    Then it prints
      """
      caught sigexit
      after
      caught sigexit
      """

  @FOG_RC_RUN_213
  Scenario: A second interrupt while one waits for its trap is dropped
    When rc runs the script
      """
      fn sigint { echo caught interrupt }
      rc -c 'for(n in 1 2) echo -n interrupt >/proc/'$pid'/note'
      echo after
      """
    Then it prints
      """
      caught interrupt
      after
      """

  @FOG_RC_RUN_213
  Scenario: A second hangup while one waits for its trap runs the trap again
    When rc runs the script
      """
      fn sighup { echo caught hangup }
      rc -c 'for(n in 1 2) echo -n hangup >/proc/'$pid'/note'
      echo after
      """
    Then it prints
      """
      caught hangup
      caught hangup
      after
      """

  @FOG_RC_RUN_213
  Scenario: A forked rc posted a note it traps exits rather than running the trap
    When rc runs the script
      """
      fn sighup { echo caught by $who }
      who=parent
      @{ who=child; me=`{cat /dev/ppid}; echo -n hangup >/proc/$me/note; echo after in child }
      echo after in parent
      """
    Then it prints
      """
      after in parent
      """

  @FOG_RC_RUN_213
  Scenario Outline: A note that interrupts rc's wait for a child leaves rc waiting until the child is done
    When rc runs the script
      """
      fn sighup { waited=$status; echo caught hangup }
      <command>
      ~ $waited *3 && echo waited
      """
    Then it prints
      """
      child done
      caught hangup
      waited
      """

    Examples:
      | command                                                                            |
      | rc -c 'echo -n hangup >/proc/'$pid'/note; echo child done; exit 3'                  |
      | @{ echo -n hangup >/proc/$pid/note; echo child done; exit 3 }                      |
      | echo \| @{ cat >/dev/null; echo -n hangup >/proc/$pid/note; echo child done; exit 3 } |

  @FOG_RC_RUN_213
  Scenario: An interrupt runs sigint
    When rc runs the script
      """
      fn sigint { echo caught interrupt }
      echo -n interrupt >/proc/$pid/note
      echo after
      """
    Then it prints
      """
      caught interrupt
      after
      """

  @FOG_RC_RUN_214
  Scenario: A note rc traps but has no function for ends it as it would exit
    When rc runs the script
      """
      rc -c 'echo -n hangup >/proc/$pid/note; echo not reached'
      ~ $status '' && echo ended cleanly
      """
    Then it prints
      """
      ended cleanly
      """

  @FOG_RC_RUN_214
  Scenario: A note rc does not trap ends it with the note as its status
    When rc runs the script
      """
      rc -c 'echo -n bogus >/proc/$pid/note; echo not reached'
      ~ $status *': bogus' && echo ended by bogus
      """
    Then it prints
      """
      ended by bogus
      """

  @FOG_RC_RUN_215
  Scenario: A non-interactive rc with no sigint runs down to its end on an interrupt
    When rc runs the script
      """
      rc -c 'echo -n interrupt >/proc/$pid/note; echo not reached'
      ~ $status '' && echo ended cleanly
      """
    Then it prints
      """
      ended cleanly
      """

  @FOG_RC_RUN_216
  Scenario: A hangup that interrupts the write of an interactive rc's prompt runs its trap at once
    The trap cannot wait for the command to be read, as reading one clears the traps waiting.

    When rc -i reads "echo after" from a file server, and a hangup interrupts the write of its first prompt to the server
    Then it prints nothing

  @FOG_RC_RUN_216
  Scenario: An interrupt while an interactive rc waits to read prints a newline and prompts again
    When rc -i reads "echo after" from a file server, and is interrupted as it waits to read
    Then it prints, ending with a prompt
      """
      % 
      % after
      % 
      """

  @FOG_RC_RUN_217
  Scenario: rm removes each file named, and reports one it cannot remove and goes on
    When rc runs the script
      """
      echo >/tmp/rm1; echo >/tmp/rm2
      rm /tmp/rm1 /dev/null /dev/nonesuch /tmp/rm2 >[2=1]
      ~ $status *'file does not exist'* && echo the status is the last error
      rm /tmp/rm1 >[2]/dev/null || echo rm1 is gone
      rm /tmp/rm2 >[2]/dev/null || echo rm2 is gone
      """
    Then it prints
      """
      rm: /dev/null: permission denied
      rm: /dev/nonesuch: file does not exist: '/dev/nonesuch'
      the status is the last error
      rm1 is gone
      rm2 is gone
      """

  @FOG_RC_RUN_217
  Scenario: rm -f says nothing of a file it cannot remove, and succeeds
    When rc runs the script
      """
      rm -f /dev/null >[2=1]
      ~ $status '' && echo quiet
      """
    Then it prints
      """
      quiet
      """

  @FOG_RC_RUN_218
  Scenario: rm -r removes a directory and everything in it
    When rc runs the script
      """
      mkdir -p /tmp/rmt/a/b
      echo >/tmp/rmt/a/f; echo >/tmp/rmt/g
      rm /tmp/rmt >[2]/dev/null || echo not without -r
      rm -r /tmp/rmt && rm /tmp/rmt >[2]/dev/null || echo all gone
      """
    Then it prints
      """
      not without -r
      all gone
      """

  @FOG_RC_RUN_218
  Scenario: rm with an unknown flag prints its usage
    When rc runs the script
      """
      rm -x /tmp/a >[2=1]
      ~ $status *usage && echo usage
      """
    Then it prints
      """
      usage: rm [-fr] file ...
      usage
      """

  @FOG_RC_RUN_218
  Scenario: rm -r reports a file that is not there as rm does
    When rc runs the script
      """
      rm -r /dev/rmnone >[2=1]
      """
    Then it prints
      """
      rm: /dev/rmnone: file does not exist: '/dev/rmnone'
      """

  @FOG_RC_RUN_219
  Scenario: read copies one line of its input, and with -n that many, and with -m all of them
    When rc runs the script
      """
      {echo one; echo two; echo three} | read
      {echo one; echo two; echo three} | read -n 2
      {echo one; echo two; echo three} | read -m
      """
    Then it prints
      """
      one
      one
      two
      one
      two
      three
      """

  @FOG_RC_RUN_219
  Scenario: read -c copies that many bytes, and -r that many runes
    When rc runs the script
      """
      echo hello | read -c 3; echo
      echo héllo | read -r 2; echo
      """
    Then it prints
      """
      hel
      hé
      """

  @FOG_RC_RUN_220
  Scenario: read at the end of its input fails with eof, and reads the files it is given in turn
    When rc runs the script
      """
      read </dev/null
      ~ $status *eof && echo eof
      echo a >/tmp/rd1; echo b >/tmp/rd2
      read /tmp/rd1 /tmp/rd2
      """
    Then it prints
      """
      eof
      a
      b
      """

  @FOG_RC_RUN_220
  Scenario: read of nothing is no eof, a short read is none either, and a rune ends where its count does
    When rc runs the script
      """
      read -c 0 </dev/null && echo reading no bytes is no eof
      read -c 5 </dev/null || echo bytes at eof
      echo ab | read -c 5 && echo a short read is no eof
      read -r 5 </dev/null && echo runes at eof are no failure
      read </dev/null || echo a line at eof
      echo -n ab | read -r 1; echo
      {read </dev/null; echo nothing was written for the line} | cat
      echo after
      """
    Then it prints
      """
      reading no bytes is no eof
      bytes at eof
      ab
      a short read is no eof
      runes at eof are no failure
      a line at eof
      a
      nothing was written for the line
      after
      """

  @FOG_RC_RUN_220
  Scenario: read -c asks for what is left of its count, a piece at a time
    Given a file server holding "notes" with "hello", on descriptor 3, giving at most 1 byte a read
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      read -c 3 /tmp/fs/notes; echo
      read -r 0 /tmp/fs/notes
      """
    Then it prints
      """
      hel
      """
    And the largest read the file server was asked for was 3 bytes

  @FOG_RC_RUN_220
  Scenario: read -r 0 reads nothing at all
    Given a file server holding "notes" with "hello", on descriptor 3
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      read -r 0 /tmp/fs/notes && echo none read
      """
    Then it prints
      """
      none read
      """
    And the file server was asked for no reads

  @FOG_RC_RUN_220
  Scenario: read reports a read that fails, and exits with read error
    Given a file server holding "notes" with "hello", on descriptor 3, whose reads fail with "no reading"
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      read /tmp/fs/notes >[2=1]; ~ $status *'read error' && echo read error
      """
    Then it prints
      """
      read: error reading /tmp/fs/notes: no reading
      read error
      """

  @FOG_RC_RUN_220
  Scenario: read -r warns of a rune its input ends within, and copies what it read
    Given "/tmp/partial" holds "a\xC3"
    When rc runs the script, its \x escapes bytes
      """
      read -r 2 /tmp/partial >[2=1] && echo
      """
    Then it prints
      """
      warning: partial rune at end of /tmp/partial: 
      a�
      """

  @FOG_RC_RUN_220
  Scenario: read reports a file it cannot open, and prints its usage for an unknown flag
    When rc runs the script
      """
      read /dev/nonesuch >[2=1]
      ~ $status *open && echo open
      read -x >[2=1]
      ~ $status *usage && echo usage
      """
    Then it prints
      """
      read: can't open /dev/nonesuch: file does not exist: '/dev/nonesuch'
      open
      usage: read [ -m | -n nlines | -c nbytes | -r nrunes ] [ file ... ]
      usage
      """

  @FOG_RC_RUN_221
  Scenario: test asks of a file whether it is there, a plain file or a directory, not empty, and what it may be opened for
    When rc runs the script
      """
      echo x >/tmp/tf; echo -n >/tmp/te; mkdir -p /tmp/td
      test -f /tmp/tf && echo f
      test -f /tmp/td || echo td is no plain file
      test -d /tmp/td && echo d
      test -e /tmp/tnone || echo tnone is not there
      test -s /tmp/tf && echo s
      test -s /tmp/te || echo te is empty
      test -r /tmp/tf -a -w /tmp/tf && echo rw
      test -x /tmp/tf || echo tf is not executable
      test -A /tmp/tf -o -L /tmp/tf -o -T /tmp/tf || echo tf is neither append-only, exclusive nor temporary
      test -c -o -b -o -u -o -g || echo -c, -b, -u and -g take no operand and are never true
      """
    Then it prints
      """
      f
      td is no plain file
      d
      tnone is not there
      s
      te is empty
      rw
      tf is not executable
      tf is neither append-only, exclusive nor temporary
      -c, -b, -u and -g take no operand and are never true
      """

  @FOG_RC_RUN_221
  Scenario: test compares strings, and numbers in any base strtol reads
    When rc runs the script
      """
      test -n abc && echo n
      test -n '' || echo the empty string is not -n
      test -z '' && echo z
      test abc && echo abc is not empty
      test '' || echo the empty string is
      test abc '=' abc && echo equal
      test abc '!=' abd && echo unequal
      test 3 -lt 10 -a 10 -gt 3 && echo lt gt
      test 3 -le 3 -a 3 -ge 3 && echo le ge
      test 3 -ne 4 && echo ne
      test 010 -eq 8 && echo octal
      test 0x10 -eq 16 && echo hex
      test x -eq 1 >[2=1] || echo x is no number, so -eq is left over
      """
    Then it prints
      """
      n
      the empty string is not -n
      z
      abc is not empty
      the empty string is
      equal
      unequal
      lt gt
      le ge
      ne
      octal
      hex
      test: unexpected operator/operand: -eq
      x is no number, so -eq is left over
      """

  @FOG_RC_RUN_222
  Scenario: test negates and groups
    When rc runs the script
      """
      test ! -e /tmp/tnone && echo not
      test ! ! -n x && echo not not
      test -e /tmp/tnone -o -n x && echo or
      test -n x -a -e /tmp/tnone || echo and
      test '(' -n x -o -e /tmp/tnone ')' -a -z '' && echo grouped
      """
    Then it prints
      """
      not
      not not
      or
      and
      grouped
      """

  @FOG_RC_RUN_222
  Scenario: test run as [ wants a closing ]
    Given the executable "/tmp/[" holds "#!/bin/test", which 9front would need chmod for
    When rc runs the script
      """
      '/tmp/[' ']' && echo closed
      '/tmp/[' >[2=1]
      """
    Then it prints
      """
      closed
      test: ] missing
      """

  @FOG_RC_RUN_222
  Scenario: test with no expression fails with usage, and one it cannot parse is bad syntax
    When rc runs the script
      """
      test; ~ $status *usage && echo usage
      test -n x y >[2=1]; ~ $status *'bad syntax' && echo bad syntax
      test -f >[2=1]
      test '(' -n x >[2=1]
      test -t x >[2=1]
      """
    Then it prints
      """
      usage
      test: unexpected operator/operand: y
      bad syntax
      test: argument expected
      test: argument expected
      test: not a valid file descriptor number 
      """

  @FOG_RC_RUN_223
  Scenario: test asks whether a descriptor is the console, and compares modification times
    When rc runs the script
      """
      echo x >/tmp/tt
      test -t 1 || echo not the console
      test /tmp/tt -older 1h || echo not an hour old
      test /tmp/tt -older 4000000000 && echo older than 2096
      test /tmp/tt -ot /tmp/tt || echo not older than itself
      test /tmp/tt -nt /tmp/tt || echo not newer than itself
      test /tmp/tt -older 1x >[2=1]
      """
    Then it prints
      """
      not the console
      not an hour old
      older than 2096
      not older than itself
      not newer than itself
      test: bad time syntax, 1x
      """

  @FOG_RC_RUN_222
  Scenario: test takes the operand of a branch it does not evaluate, and reports what is missing
    When rc runs the script
      """
      test '' -a x || echo the right of a false -a is taken but not asked
      test '' -o -e /dev/null && echo the right of a false -o is asked
      test x -a && echo a trailing -a asks nothing more
      test abc -a def && echo both strings are not empty
      test 3 -gt 3 || echo 3 is not greater than 3
      test 3 -lt 3 || echo 3 is not less than 3
      test 1 -foo 2 >[2=1]
      test 1 -eq >[2=1]
      test '(' x y >[2=1]
      test -n >[2=1]
      test -z >[2=1]
      test a '=' >[2=1]
      test a '!=' >[2=1]
      test a -older >[2=1]
      test a -ot >[2=1]
      test a -nt >[2=1]
      """
    Then it prints
      """
      the right of a false -a is taken but not asked
      the right of a false -o is asked
      a trailing -a asks nothing more
      both strings are not empty
      3 is not greater than 3
      3 is not less than 3
      test: unexpected operator/operand: -foo
      test: unexpected operator/operand: -eq
      test: ) expected
      test: argument expected
      test: argument expected
      test: argument expected
      test: argument expected
      test: argument expected
      test: argument expected
      test: argument expected
      """

  @FOG_RC_RUN_222
  Scenario: test opens no file in a branch it does not evaluate
    Given a file server holding "notes" with "hello", on descriptor 3
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      test x -o -r /tmp/fs/notes && echo x
      test '' -a -r /tmp/fs/notes || echo not the empty string
      test x -o '(' '' -o -r /tmp/fs/notes ')' && echo x or a group
      test x -o '(' y -a -r /tmp/fs/notes ')' && echo x or another group
      """
    Then it prints
      """
      x
      not the empty string
      x or a group
      x or another group
      """
    And the file server was asked to open nothing

  @FOG_RC_RUN_223
  Scenario: test -t asks of standard output with no operand, and is true of a descriptor open on /dev/cons
    When rc runs the script
      """
      test -t || echo standard output is not the console
      test -t >>/dev/cons && echo standard output on the console is
      test -t 9 || echo descriptor 9 is not open
      test -t 3 <[3]/dev/cons && echo descriptor 3 is the console
      test -t 4 <[4]/dev/null || echo descriptor 4 is not
      """
    Then it prints
      """
      standard output is not the console
      standard output on the console is
      descriptor 9 is not open
      descriptor 3 is the console
      descriptor 4 is not
      """

  @FOG_RC_RUN_223
  Scenario: test -older counts a time with units back from now, and takes one without as a time
    Given "/tmp/old" holds "x"
    And the clock moves on by 7200 seconds
    And "/tmp/new" holds "y"
    When rc runs the script
      """
      test /tmp/old -older 1h && echo older than an hour
      test /tmp/old -older 3h || echo not three hours old
      test /tmp/old -older 119m && echo older than 119 minutes
      test /tmp/old -older 121m || echo not 121 minutes old
      test /tmp/old -older 1h59m59s && echo older than an hour, 59 minutes and 59 seconds
      test /tmp/old -older 1 || echo not older than the first second
      test /tmp/none -older 1s || echo what is not there is not older
      test /tmp/old -ot /tmp/new && echo old is older than new
      test /tmp/new -nt /tmp/old && echo new is newer than old
      """
    Then it prints
      """
      older than an hour
      not three hours old
      older than 119 minutes
      not 121 minutes old
      older than an hour, 59 minutes and 59 seconds
      not older than the first second
      what is not there is not older
      old is older than new
      new is newer than old
      """

  @FOG_RC_RUN_224
  Scenario: mount prints its usage for flags it cannot take, and reports a file it cannot open unless -q
    When rc runs the script
      """
      mount >[2=1]; ~ $status *usage && echo usage
      mount -ab /x /y >[2=1]; ~ $status *usage && echo usage again
      mount -k >[2=1]; ~ $status *usage && echo usage once more
      mount -z /x /y >[2=1]; ~ $status *usage && echo usage for -z
      mount /dev/nonesuch /n/x >[2=1]; ~ $status *open && echo open
      mount -q /dev/nonesuch /n/x; ~ $status '' && echo quiet
      """
    Then it prints
      """
      usage: mount [-a|-b] [-cCnNq] [-k keypattern] /srv/service dir [spec]
      usage
      usage: mount [-a|-b] [-cCnNq] [-k keypattern] /srv/service dir [spec]
      usage again
      usage: mount [-a|-b] [-cCnNq] [-k keypattern] /srv/service dir [spec]
      usage once more
      usage: mount [-a|-b] [-cCnNq] [-k keypattern] /srv/service dir [spec]
      usage for -z
      mount: can't open /dev/nonesuch: file does not exist: '/dev/nonesuch'
      open
      quiet
      """

  @FOG_RC_RUN_225
  Scenario: mount attaches to the file server on a descriptor as the user, with or without -n
    Given a file server holding "notes" with "hello", on descriptor 3
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      cat /tmp/fs/notes
      """
    Then it prints
      """
      hello
      """
    And the file server was attached as "glenda" to ""

  @FOG_RC_RUN_225
  Scenario: mount -N attaches as none, to the tree its spec names
    Given a file server holding "notes" with "hello", on descriptor 3
    When rc runs the script
      """
      mkdir /tmp/fs
      mount -N /fd/3 /tmp/fs work
      cat /tmp/fs/notes
      cat /dev/user; echo
      mkdir /tmp/nodev
      @{rfork n; bind /tmp/nodev /dev; mount -N /fd/3 /tmp/fs >[2=1]; ~ $status *becomenone && echo not none}
      """
    Then it prints
      """
      hello
      glenda
      mount: can't become none: file does not exist: '/dev/user'
      not none
      """
    And the file server was attached as "none" to "work"
    And the file server was asked to authenticate no one

  @FOG_RC_RUN_226
  Scenario: mount -c lets files be made in the mount, which takes none without it
    Given a file server holding "notes" with "hello", on descriptor 3
    When rc runs the script
      """
      mkdir /tmp/fs /tmp/fs2
      mount -nc /fd/3 /tmp/fs
      echo made >/tmp/fs/new && cat /tmp/fs/new
      mount -ncc /fd/3 /tmp/fs2
      echo twice >/tmp/fs2/twice && cat /tmp/fs2/twice
      mount -n /fd/3 /tmp/fs
      echo lost >/tmp/fs/other >[2=1]
      """
    Then it prints
      """
      made
      twice
      /tmp/s:7: > can't create: /tmp/fs/other: mounted directory forbids creation: '/tmp/fs/other'
      """

  @FOG_RC_RUN_226
  Scenario: mount -a and -b put the file server after or before what is mounted there
    Given a file server holding "notes" with "hello", on descriptor 3
    When rc runs the script
      """
      mkdir /tmp/u; echo local >/tmp/u/notes
      mount -na /fd/3 /tmp/u; cat /tmp/u/notes
      mount -nb /fd/3 /tmp/u; cat /tmp/u/notes
      mkdir /tmp/v; echo local >/tmp/v/notes; echo mine >/tmp/v/mine
      mount -naa /fd/3 /tmp/v; cat /tmp/v/notes
      mount -nbb /fd/3 /tmp/v; cat /tmp/v/notes /tmp/v/mine
      mkdir /tmp/k /tmp/c; echo local >/tmp/c/notes
      mount -n -k 'proto=p9any' /fd/3 /tmp/k; cat /tmp/k/notes
      mount -naC /fd/3 /tmp/c; cat /tmp/c/notes
      """
    Then it prints
      """
      local
      hello
      local
      hello
      mine
      hello
      local
      """

  @FOG_RC_RUN_226
  Scenario: mount reports a mount that fails, unless -q
    Given a file server holding "notes" with "hello", on descriptor 3
    When rc runs the script
      """
      mount -n /fd/3 /tmp/nonesuch >[2=1]; ~ $status *mount && echo failed
      mount -nq /fd/3 /tmp/nonesuch; ~ $status '' && echo quiet
      """
    Then it prints
      """
      mount: mount /tmp/nonesuch: file does not exist: '/tmp/nonesuch'
      failed
      quiet
      """

  @FOG_RC_RUN_227
  Scenario: sleep sleeps the seconds it is given and succeeds, with none or nonsense at once
    When rc runs the script
      """
      sleep 0.01 && echo slept a hundredth
      sleep && echo slept for nothing
      sleep x && echo slept for nonsense
      sleep -1 && echo slept for less than nothing
      """
    Then it prints
      """
      slept a hundredth
      slept for nothing
      slept for nonsense
      slept for less than nothing
      """

  @FOG_RC_RUN_228
  Scenario: unmount takes a whole mount point, or one member of its union, named as mount names them
    When rc runs the script
      """
      mkdir -p /tmp/ua /tmp/ub /tmp/um; echo a >/tmp/ua/a; echo b >/tmp/ub/b
      bind /tmp/ua /tmp/um; bind -a /tmp/ub /tmp/um
      unmount /tmp/ua /tmp/um
      cat /tmp/um/b; test -e /tmp/um/a || echo a is gone
      unmount /tmp/um && echo unmounted
      test -e /tmp/um/b || echo b is gone
      unmount /tmp/um >[2=1]; ~ $status *'/tmp/um: not mounted' && echo its status says so
      bind /tmp/ua /tmp/um; unmount /tmp/ub /tmp/um >[2=1]
      unmount /dev/none /tmp/um >[2=1]
      unmount >[2=1]; ~ $status *usage && echo usage
      """
    Then it prints
      """
      b
      a is gone
      unmounted
      b is gone
      unmount: /tmp/um: not mounted
      its status says so
      unmount: /tmp/um: not in union
      unmount: /tmp/um: file does not exist: '/dev/none'
      usage: unmount mountpoint
             unmount mounted mountpoint
      usage
      """

  @FOG_RC_RUN_229
  Scenario: auth/newns -a runs a command in the namespace a file adds to, as libauth's addns reads it
    When rc runs the script
      """
      mkdir -p /tmp/na /tmp/nb /tmp/nc /tmp/nd; echo a >/tmp/na/f; echo b >/tmp/nb/g; echo d >/tmp/nd/h
      x=nb
      cat >/tmp/ns <<'!'
      # a comment, and a line indented
         bind /tmp/na /tmp/nc
      bind -a /tmp/$x /tmp/nc
      'bind' -b '/tmp/nd' /tmp/nb
      nonesuch op
      . /tmp/ns3
      cd /tmp/nc
      !
      auth/newns -a -n /tmp/ns rc -c 'cat f g; cat /tmp/nb/h'
      test -e /tmp/nc/f || echo the namespace outside is as it was
      echo -n bind /tmp/na /tmp/nd >/tmp/ns4
      auth/newns -a -n /tmp/ns4 cat /tmp/nd/h
      auth/newns -a -n /tmp/nonesuch rc -c 'echo ran without the namespace'
      auth/newns -x >[2=1]; ~ $status *usage && echo usage
      """
    Then it prints
      """
      a
      b
      d
      the namespace outside is as it was
      d
      ran without the namespace
      usage: auth/newns [-ad] [-n namespace] [cmd [args...]]
      usage
      """

  @FOG_RC_RUN_229
  Scenario: auth/newns -d prints each line of the namespace file it runs, and what fails
    Given 9front has factotum and #c/drivers, which Fog has not, so this runs on Fog alone
    When rc runs the script
      """
      echo 'bind /dev/zz /tmp' >/tmp/ns
      echo 'unmount /tmp' >>/tmp/ns
      auth/newns -a -d -n /tmp/ns rc -c 'echo done' >[2=1]
      """
    Then it prints
      """
      open /mnt/factotum/rpc: file does not exist: '/mnt/factotum/rpc'
      open #c/drivers: file does not exist: '#c/drivers'
      bind /dev/zz /tmp 
      addns: bind: /dev/zz /tmp: file does not exist: '/dev/zz'
      unmount /tmp 
      done
      """

  @FOG_RC_RUN_229
  Scenario: auth/newns builds the namespace of /lib/namespace, the one the kernel booted with, as the user
    Given 9front's /lib/namespace is its own, so this runs on Fog alone
    When rc runs the script
      """
      x=`{echo /* /bin/* /dev/* /net/*}
      y=`{auth/newns /bin/rc -c 'echo /* /bin/* /dev/* /net/*'}
      ~ $"x $"y && echo the same
      auth/newns /bin/rc -c 'echo $user $home; cat /env/user; echo'
      """
    Then it prints
      """
      the same
      glenda /usr/glenda
      glenda
      """

  @FOG_RC_RUN_230
  Scenario: aux/listen1 -1t runs the command once, on the call it takes, with the call as its input and output
    Given 9front's oracle has no route to its loopback and a listen1 older than -q, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1tq 'tcp!127.0.0.1!17091' /bin/echo hello &
      sleep 1
      {
          n=`{read -c 11 <[0=3]}
          echo -n connect 127.0.0.1!17091 >[1=3]
          cat /net/tcp/$n/data
      } <>[3]/net/tcp/clone
      """
    Then it prints
      """
      hello
      """

  @FOG_RC_RUN_230
  Scenario: aux/listen1 without -t runs the command as none, in the namespace newns builds, with $net naming the call
    Given 9front's oracle has no route to its loopback and a listen1 older than -q, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1q 'tcp!127.0.0.1!17092' /bin/rc -c 'cat /dev/user; echo; ~ $net /net/tcp/* && echo net names the call' &
      sleep 1
      {
          n=`{read -c 11 <[0=3]}
          echo -n connect 127.0.0.1!17092 >[1=3]
          cat /net/tcp/$n/data
      } <>[3]/net/tcp/clone
      """
    Then it prints
      """
      none
      net names the call
      """

  @FOG_RC_RUN_230
  Scenario: aux/listen1 prints its usage without an address and command, and fails an address it cannot announce
    Given 9front's oracle has no route to its loopback and a listen1 older than -q, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -t tcp!127.0.0.1!17093 >[2=1]; ~ $status *usage && echo usage
      aux/listen1 -tq bogus /bin/echo >[2=1]
      """
    Then it prints
      """
      usage: aux/listen1 [-1tq] [-n namespace] [-p maxprocs] [-O msg] [-o msg] address cmd args...
      usage
      aux/listen1: announce bogus: bad dial string: bogus
      """

  @FOG_RC_RUN_230
  Scenario: aux/listen1 without -1 answers each call in a process of its own, and without -q says what it does
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -t 'tcp!127.0.0.1!17110' echo hi >/dev/null >[2]/tmp/err &
      sleep 1
      for(i in 1 2){
          {
              n=`{read -c 11 <[0=3]}
              echo -n connect 127.0.0.1!17110 >[1=3]
              cat /net/tcp/$n/data
          } <>[3]/net/tcp/clone
      }
      cat /tmp/err
      """
    Then it prints
      """
      hi
      hi
      listen tcp!127.0.0.1!17110 started
      incoming call for tcp!127.0.0.1!17110 from 127.0.0.1 in /net/tcp/2
      incoming call for tcp!127.0.0.1!17110 from 127.0.0.1 in /net/tcp/2
      """

  @FOG_RC_RUN_230
  Scenario: aux/listen1 writes -O's messages to the announcement's ctl and -o's to each call's, and fails a command it cannot run
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1tq -p 3 -O bogus -O keepalive -o bogus2 'tcp!127.0.0.1!17111' /bin/echo hi >[2=1] &
      sleep 1
      {
          n=`{read -c 11 <[0=3]}
          echo -n connect 127.0.0.1!17111 >[1=3]
          cat /net/tcp/$n/data
      } <>[3]/net/tcp/clone
      aux/listen1 -1tq 'tcp!127.0.0.1!17112' nosuchcommand >[2=1] &
      sleep 1
      {
          n=`{read -c 11 <[0=3]}
          echo -n connect 127.0.0.1!17112 >[1=3]
          cat /net/tcp/$n/data
      } <>[3]/net/tcp/clone
      sleep 1
      """
    Then it prints
      """
      /net/tcp/0/ctl: can't write bogus: unknown control request
      hi
      aux/listen1: exec: file does not exist: '/bin/nosuchcommand'
      """

  @FOG_RC_RUN_230
  Scenario: aux/listen1 takes at most 16 of each kind of option, needs each option's value, and fails a namespace it cannot build
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -o 1 -o 2 -o 3 -o 4 -o 5 -o 6 -o 7 -o 8 -o 9 -o 10 -o 11 -o 12 -o 13 -o 14 -o 15 -o 16 -o 17 a b >[2=1]
      aux/listen1 -O 1 -O 2 -O 3 -O 4 -O 5 -O 6 -O 7 -O 8 -O 9 -O 10 -O 11 -O 12 -O 13 -O 14 -O 15 -O 16 -O 17 a b >[2=1]
      for(o in -o -O -n -p -z) aux/listen1 $o >[2=1]
      aux/listen1 -z 'tcp!127.0.0.1!17108' /bin/echo >[2=1]
      aux/listen1 -1q -n /nonexistent 'tcp!127.0.0.1!17113' /bin/echo >[2=1]
      @{ rfork n; mkdir -p /tmp/nodev; bind /tmp/nodev /dev; aux/listen1 -1q 'tcp!127.0.0.1!17146' /bin/echo >[2=1] }
      mkdir -p /tmp/fake
      echo -n >/tmp/fake/cs
      aux/listen1 -tq '/tmp/fake/tcp!x!1' /bin/echo >[2=1]
      aux/listen1 -tq '/tmp/fake/tcp!x y!1' /bin/echo >[2=1]
      """
    Then it prints
      """
      aux/listen1: too many -o options
      aux/listen1: too many -O options
      usage: aux/listen1 [-1tq] [-n namespace] [-p maxprocs] [-O msg] [-o msg] address cmd args...
      usage: aux/listen1 [-1tq] [-n namespace] [-p maxprocs] [-O msg] [-o msg] address cmd args...
      usage: aux/listen1 [-1tq] [-n namespace] [-p maxprocs] [-O msg] [-o msg] address cmd args...
      usage: aux/listen1 [-1tq] [-n namespace] [-p maxprocs] [-O msg] [-o msg] address cmd args...
      usage: aux/listen1 [-1tq] [-n namespace] [-p maxprocs] [-O msg] [-o msg] address cmd args...
      usage: aux/listen1 [-1tq] [-n namespace] [-p maxprocs] [-O msg] [-o msg] address cmd args...
      aux/listen1: can't build namespace: can't open /nonexistent: file does not exist: '/nonexistent'
      aux/listen1: can't become none: file does not exist: '/dev/user'
      aux/listen1: announce /tmp/fake/tcp!x!1: 
      aux/listen1: announce /tmp/fake/tcp!x y!1: announce opening /tmp/fake/y!1: file does not exist: '/tmp/fake/y!1'
      """

  @FOG_RC_RUN_230
  Scenario: aux/listen1 writes -o's messages before the command runs, and leaves the call as standard error when it is descriptor 2
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1tq -o hangup 'tcp!127.0.0.1!17109' /bin/echo not hung up >[2]/dev/null &
      aux/listen1 -1tq 'tcp!127.0.0.1!17142' /bin/cat /nonexistent <[0=] >[1=] >[2=] &
      sleep 1
      {sleep 1} | aux/trampoline 'tcp!127.0.0.1!17109'
      {sleep 1} | aux/trampoline 'tcp!127.0.0.1!17142'
      """
    Then it prints
      """
      cat: can't open /nonexistent: file does not exist: '/nonexistent'
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline -m lets through only a caller whose ethernet address the database marks trampok
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      mkdir -p /tmp/fnet/tcp/0 /tmp/fnet/tcp/1 /tmp/fnet/tcp/2 /tmp/fnet/tcp/3 /tmp/fnet/tcp/4 /tmp/fnet/tcp/5 '#R/sys/log'
      echo -n >/sys/log/trampoline
      echo '10.0.0.1!564' >/tmp/fnet/tcp/0/local
      echo '10.0.0.2!1234' >/tmp/fnet/tcp/0/remote
      echo '10.0.0.1!564' >/tmp/fnet/tcp/1/local
      echo '10.0.0.9!1234' >/tmp/fnet/tcp/1/remote
      echo '10.0.0.3' >/tmp/fnet/tcp/2/remote
      echo -n >/tmp/fnet/tcp/2/local
      echo 'ether OK 10.0.0.9 aaaaaaaaaaaa' >/tmp/fnet/arp
      echo 'ether WAIT 10.0.0.2 bbbbbbbbbbbb' >>/tmp/fnet/arp
      echo 'short' >>/tmp/fnet/arp
      echo 'ether OK 10.0.0.2 0011aabbccdd extra' >>/tmp/fnet/arp
      echo '10.0.0.4!1234' >/tmp/fnet/tcp/4/remote
      echo '10.0.0.5!1234' >/tmp/fnet/tcp/5/remote
      echo 'ether OK 10.0.0.4 ''a b''' >>/tmp/fnet/arp
      echo 'ether OK 10.0.0.5 ''it''''s''' >>/tmp/fnet/arp
      bind /tmp/fnet /net.alt
      echo 'ether=0011aabbccdd sys=tramp' >/tmp/ndb
      echo '	trampok' >>/tmp/ndb
      echo 'ether="a b" trampok' >>/tmp/ndb
      echo 'ether=it''s trampok' >>/tmp/ndb
      ndb/cs -f /tmp/ndb >/dev/null >[2=1]
      aux/listen1 -1tq 'tcp!127.0.0.1!17120' /bin/echo through &
      aux/listen1 -1tq 'tcp!127.0.0.1!17118' /bin/echo through a space &
      aux/listen1 -1tq 'tcp!127.0.0.1!17119' /bin/echo through a quote &
      sleep 1
      {sleep 2} | aux/trampoline -m /net.alt/tcp/0 'tcp!127.0.0.1!17120'
      {sleep 2} | aux/trampoline -m /net.alt/tcp/4 'tcp!127.0.0.1!17118'
      {sleep 2} | aux/trampoline -m /net.alt/tcp/5 'tcp!127.0.0.1!17119'
      for(d in 1 2 3 /x){
          m=/net.alt/tcp/$d
          ~ $d /* && m=$d
          aux/trampoline -m $m 'tcp!127.0.0.1!1'; ~ $status *'bad mac' && echo bad mac
      }
      ifs='
      '{ lines=`{cat /sys/log/trampoline} }
      for(l in $lines){ w=`{echo $l}; echo $w(5-) }
      """
    Then it prints
      """
      through
      through a space
      through a quote
      bad mac
      bad mac
      bad mac
      bad mac
      badmac aaaaaaaaaaaa from 10.0.0.9!1234 for 10.0.0.1!564 on /net.alt
      badmac <nil> from 10.0.0.3!unknown for unknown!unknown on /net.alt
      badmac <nil> from unknown!unknown for unknown!unknown on /net.alt
      badmac <nil> from unknown!unknown for unknown!unknown on /net
      """

  @FOG_RC_RUN_230
  Scenario: aux/listen1 -1 ends once its command has run, with the command's console the call, and fails a listen that ends
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      fn call {
          {
              n=`{read -c 11 <[0=3]}
              echo -n connect 127.0.0.1!$1 >[1=3]
              cat /net/tcp/$n/data
          } <>[3]/net/tcp/clone
      }
      {sleep 1; call 17114} &
      aux/listen1 -1tq 'tcp!127.0.0.1!17114' /bin/rc -c 'echo -n to the console >/dev/cons'
      wait
      echo
      {sleep 1; call 17115} &
      aux/listen1 -1tq 'tcp!127.0.0.1!17115' echo relative
      wait
      {sleep 1; call 17116} &
      aux/listen1 -1tq 'tcp!127.0.0.1!17116' nosuchcommand >[2=1]; ~ $status *exec && echo exec
      wait
      {sleep 1; echo -n hangup >/net/tcp/0/ctl} &
      aux/listen1 -1tq 'tcp!127.0.0.1!17117' /bin/echo >[2=1]
      wait
      """
    Then it prints
      """
      to the console
      relative
      aux/listen1: exec: file does not exist: '/bin/nosuchcommand'
      exec
      aux/listen1: listen tcp!127.0.0.1!17117: listen opening /net/tcp/0/listen: listen hungup: '/net/tcp/0/listen'
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline copies its input to the call it dials and the call's data to its output
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1tq 'tcp!127.0.0.1!17094' /bin/rc -c 'read; echo bye' &
      sleep 1
      {echo hello; sleep 2} | aux/trampoline 'tcp!127.0.0.1!17094'
      """
    Then it prints
      """
      hello
      bye
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline -a joins the call it dials to another it dials
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1tq 'tcp!127.0.0.1!17095' /bin/echo from a &
      aux/listen1 -1tq 'tcp!127.0.0.1!17096' /bin/rc -c 'read >/tmp/got' &
      sleep 1
      aux/trampoline -a 'tcp!127.0.0.1!17095' 'tcp!127.0.0.1!17096'
      sleep 1
      cat /tmp/got
      """
    Then it prints
      """
      from a
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline -t ends once nothing has passed for the time given, and -o writes the call's ctl
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1tq 'tcp!127.0.0.1!17097' /bin/rc -c 'sleep 2' &
      sleep 1
      {sleep 2} | aux/trampoline -t 300 -o bogus 'tcp!127.0.0.1!17097' >[2=1]; ~ $status *timeout && echo timed out
      """
    Then it prints
      """
      aux/trampoline: can't write bogus: unknown control request
      timed out
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline -9 copies only whole 9P messages
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script, its \x escapes bytes
      """
      aux/listen1 -1tq 'tcp!127.0.0.1!17098' /bin/rc -c 'echo -n ''\x0A\x00\x00\x00hello\x0A\x0A\x00\x00''' &
      sleep 1
      {sleep 2} | aux/trampoline -9 'tcp!127.0.0.1!17098' | {read -c 4 >/dev/null; cat}
      """
    Then it prints
      """
      hello
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline hangs up its other half once either way ends, and exits cleanly when the call's data ends
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1tq 'tcp!127.0.0.1!17103' /bin/echo short &
      aux/listen1 -1tq 'tcp!127.0.0.1!17104' /bin/rc -c 'sleep 1; echo late' >[2]/dev/null &
      sleep 1
      aux/trampoline 'tcp!127.0.0.1!17103' < <{sleep 2 >[2]/dev/null}
      ~ $status '' && echo clean
      unnamed=()
      for(a in /proc/*/args) { w=`{cat $a}; ~ $#w 0 && unnamed=($unnamed $a) }
      echo $#unnamed unnamed
      aux/trampoline 'tcp!127.0.0.1!17104' </dev/null; ~ $status *hangup && echo hung up
      sleep 2
      """
    Then it prints
      """
      short
      clean
      4 unnamed
      hung up
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline -t ends what it relays once it times out, and times out a dial too slow
    Given the host's resolver answers only after 3 seconds
    When rc runs the script
      """
      aux/listen1 -1tq 'tcp!127.0.0.1!17105' /bin/rc -c 'sleep 1; echo late' >[2]/dev/null &
      sleep 1
      aux/trampoline -t 300 'tcp!127.0.0.1!17105' < <{sleep 2 >[2]/dev/null}; ~ $status *timeout && echo timed out
      sleep 1
      echo 'sys=fogtest' >/tmp/ndb
      ndb/cs -f /tmp/ndb >/dev/null >[2=1]
      aux/trampoline -t 300 'tcp!slow.example!1' >[2=1]; ~ $status *alarm && echo alarm
      """
    Then it prints
      """
      timed out
      alarm
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline -9 copies each whole message, and not one cut short, and counts each as activity
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script, its \x escapes bytes
      """
      rm -f /tmp/tlate
      aux/listen1 -1tq 'tcp!127.0.0.1!17106' /bin/rc -c 'echo -n ''\x07\x00\x00\x00ab\x0A\x07\x00\x00\x00cd\x0A\x0A\x00''' &
      sleep 1
      aux/listen1 -1tq 'tcp!127.0.0.1!17147' /bin/rc -c 'echo -n ''\x06\x00\x00\x00ab''; sleep 2; echo >/tmp/tlate; sleep 3' >[2]/dev/null &
      aux/listen1 -1tq 'tcp!127.0.0.1!17148' /bin/rc -c 'for(m in a b c){ echo -n ''\x05\x00\x00\x00''$m; sleep 0.4 }; echo -n ''\x0A\x00\x00\x00ef''' >[2]/dev/null &
      sleep 1
      aux/trampoline -9 'tcp!127.0.0.1!17106' < <{sleep 2 >[2]/dev/null} >/tmp/out
      ~ $status '' && echo clean
      {read -c 4 >/dev/null; read -c 3; read -c 4 >/dev/null; cat} </tmp/out
      aux/trampoline -9 'tcp!127.0.0.1!17147' < <{sleep 5 >[2]/dev/null} >[1=]
      test -e /tmp/tlate || echo a write that fails ends it, before what it relays goes on
      aux/trampoline -9 -t 600 'tcp!127.0.0.1!17148' < <{sleep 2 >[2]/dev/null} >/tmp/out
      {for(i in 1 2 3){ read -c 4 >/dev/null; read -c 1 }; cat} </tmp/out
      echo
      """
    Then it prints
      """
      clean
      ab
      cd
      a write that fails ends it, before what it relays goes on
      abc
      """

  @FOG_RC_RUN_231
  Scenario: dial takes at most 127 bytes of the address, and an address without its network, with #'s device unslashed or with a / not after a # as it is
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1tq 'tcp!127.0.0.1!17107' /bin/echo cut short &
      sleep 1
      {sleep 2} | aux/trampoline '/net/./././././././././././././././././././././././././././././././././././././././././././././././././././tcp!127.0.0.01!171070'
      aux/trampoline '!x' >[2=1]
      aux/trampoline '#Itcp!127.0.0.1!1' >[2=1]
      aux/trampoline 'x/tcp!127.0.0.1!1' >[2=1]
      mkdir -p /tmp/alt/tcp/clone
      bind /tmp/alt /net.alt
      aux/trampoline 'tcp!127.0.0.1!1' >[2=1]
      """
    Then it prints
      """
      cut short
      aux/trampoline: dial !x: file does not exist: '/net//clone'
      aux/trampoline: dial #Itcp!127.0.0.1!1: file does not exist: '/net/#Itcp'
      aux/trampoline: dial x/tcp!127.0.0.1!1: file does not exist: '/net/x'
      aux/trampoline: dial tcp!127.0.0.1!1: connection refused
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline fails a call it cannot dial, -m every caller, and prints its usage
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/trampoline 'tcp!127.0.0.1!1' >[2=1]
      aux/trampoline -m /net/tcp/0 'tcp!127.0.0.1!1'; ~ $status *'bad mac' && echo bad mac
      aux/trampoline >[2=1]
      """
    Then it prints
      """
      aux/trampoline: dial tcp!127.0.0.1!1: connection refused
      bad mac
      usage: trampoline [-9] [-a addr] [-m netdir] [-o opt] [-t timeout] addr
      """

  @FOG_RC_RUN_231
  Scenario: dial takes a network directory from the address, or tries /net and then /net.alt, and through cs each answer until one is taken
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -tq '/net/tcp!127.0.0.1!17121' /bin/echo a >/dev/null >[2=1] &
      aux/listen1 -tq '#I/tcp!127.0.0.1!17122' /bin/echo b >/dev/null >[2=1] &
      sleep 1
      {sleep 1} | aux/trampoline '/net/tcp!127.0.0.1!17121'
      {sleep 1} | aux/trampoline '#I/tcp!127.0.0.1!17122'
      echo 'sys=two ip=127.0.0.2 ip=127.0.0.1' >/tmp/ndb
      echo 'tcp=svc port=17122' >>/tmp/ndb
      ndb/cs -f /tmp/ndb >/dev/null >[2=1]
      {sleep 1} | aux/trampoline 'tcp!two!svc'
      aux/trampoline 'tcp!two!nosuchsvc' >[2=1]
      aux/trampoline 'tcp!127.0.0.1!1' >[2=1]
      unmount /srv/cs /net
      bind '#I' /net.alt
      unmount '#I' /net
      aux/listen1 -1tq '/net.alt/tcp!127.0.0.1!17124' /bin/echo c >/dev/null >[2=1] &
      sleep 1
      {sleep 1} | aux/trampoline 'tcp!127.0.0.1!17124'
      aux/trampoline 'tcp!127.0.0.1!1' >[2=1]
      aux/trampoline 'foo!127.0.0.1!1' >[2=1]
      aux/trampoline '/nonexistent/tcp!127.0.0.1!17124' >[2=1]
      aux/trampoline tcp >[2=1]
      """
    Then it prints
      """
      a
      b
      b
      aux/trampoline: dial tcp!two!nosuchsvc: cs: can't translate service
      aux/trampoline: dial tcp!127.0.0.1!1: connection refused
      c
      aux/trampoline: dial tcp!127.0.0.1!1: connection refused
      aux/trampoline: dial foo!127.0.0.1!1: file does not exist: '/net/foo'
      aux/trampoline: dial /nonexistent/tcp!127.0.0.1!17124: file does not exist: '/nonexistent'
      aux/trampoline: dial tcp: file does not exist: '/net/net'
      """

  @FOG_RC_RUN_230
  Scenario: announce takes a network directory from the address, cs's translation, or the address as it is without cs
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      echo 'tcp=svc port=17123' >/tmp/ndb
      ndb/cs -f /tmp/ndb >/dev/null >[2=1]
      aux/listen1 -1tq 'tcp!127.0.0.1!svc' /bin/echo through cs >/dev/null >[2=1] &
      sleep 1
      {sleep 1} | aux/trampoline 'tcp!127.0.0.1!17123'
      aux/listen1 -1tq 'tcp!*!nosuchsvc' /bin/echo >[2=1]
      aux/listen1 -1tq '/tcp!*!1' /bin/echo >[2=1]
      aux/listen1 -1tq 'foo!*!1' /bin/echo >[2=1]
      aux/listen1 -1tq '/net.alt/tcp!*!1' /bin/echo >[2=1]
      aux/listen1 -1tq '!foo' /bin/echo >[2=1]
      """
    Then it prints
      """
      through cs
      aux/listen1: announce tcp!*!nosuchsvc: cs: can't translate service
      aux/listen1: announce /tcp!*!1: bad dial string: /tcp!*!1
      aux/listen1: announce foo!*!1: announce opening /net/foo/clone: file does not exist: '/net/foo'
      aux/listen1: announce /net.alt/tcp!*!1: announce opening /net.alt/tcp/clone: file does not exist: '/net.alt/tcp'
      aux/listen1: announce !foo: cs: bad query
      """

  @FOG_RC_RUN_231
  Scenario: aux/trampoline -t relays what passes and ends once nothing has, and its statuses say why it ended
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      aux/listen1 -1tq 'tcp!127.0.0.1!17125' /bin/rc -c 'echo quick; sleep 3' >/dev/null >[2=1] &
      sleep 1
      {sleep 3} | aux/trampoline -t 500 'tcp!127.0.0.1!17125'; ~ $status *': timeout' && echo timeout
      aux/trampoline 'tcp!127.0.0.1!1' >[2]/dev/null; ~ $status *': dial tcp!127.0.0.1!1: connection refused' && echo refused
      aux/trampoline >[2]/dev/null; ~ $status *': usage' && echo usage
      aux/trampoline -z x >[2]/dev/null; ~ $status *': usage' && echo usage
      aux/trampoline -o 1 -o 2 -o 3 -o 4 -o 5 -o 6 -o 7 -o 8 -o 9 -o 10 -o 11 -o 12 -o 13 -o 14 -o 15 -o 16 -o 17 x >[2=1]
      aux/trampoline -o 1 -o 2 -o 3 -o 4 -o 5 -o 6 -o 7 -o 8 -o 9 -o 10 -o 11 -o 12 -o 13 -o 14 -o 15 -o 16 'tcp!127.0.0.1!1' >[2=1]
      """
    Then it prints
      """
      quick
      timeout
      refused
      usage
      usage
      aux/trampoline: too many -o options
      aux/trampoline: dial tcp!127.0.0.1!1: connection refused
      """

  @FOG_RC_RUN_232
  Scenario: aux/listen runs a trusted service's file for each call to the port the file is named for
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    And the executable "/tmp/tcp17099" holds "#!/bin/rc\x0Aecho hello from $1 over $2, as `{cat /dev/user}", which 9front would need chmod for
    When rc runs the script
      """
      aux/listen -iq -t /tmp -a 127.0.0.1 tcp >/dev/null >[2]/dev/null &
      sleep 1
      for(i in 1 2){
          {
              n=`{read -c 11 <[0=3]}
              echo -n connect 127.0.0.1!17099 >[1=3]
              cat /net/tcp/$n/data
          } <>[3]/net/tcp/clone
      }
      """
    Then it prints
      """
      hello from tcp17099 over tcp, as glenda
      hello from tcp17099 over tcp, as glenda
      """

  @FOG_RC_RUN_232
  Scenario: aux/listen runs a service as none in the namespace newns builds, and not a namespace file
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    And the executable "/tmp/tcp17100" holds "#!/bin/rc\x0Aecho as `{cat /dev/user}", which 9front would need chmod for
    And the executable "/tmp/tcp17101.namespace" holds "bind /tmp /n", which 9front would need chmod for
    When rc runs the script
      """
      aux/listen -iq -d /tmp -a 127.0.0.1 tcp >/dev/null >[2]/dev/null &
      sleep 1
      {
          n=`{read -c 11 <[0=3]}
          echo -n connect 127.0.0.1!17100 >[1=3]
          cat /net/tcp/$n/data
      } <>[3]/net/tcp/clone
      """
    Then it prints
      """
      as none
      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs translates an address into the clone file of its network and the address to give it
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'tcp=rcpu port=17019' >/tmp/ndb
      echo 'tcp=9fs port=564 restricted' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs 'tcp!*!17019' 'tcp!*!rcpu' 'net!*!9fs' 'tcp!*!17019!r' foo!bar!baz foo!bar
      """
    Then it prints
      """
      /tmp/net/tcp/clone 17019

      /tmp/net/tcp/clone 17019

      /tmp/net/tcp/clone 564!r

      /tmp/net/tcp/clone 17019!r

      /tmp/net/foo/clone bar!baz

      /tmp/net/foo/clone bar

      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs translates a host's address, or a name the database gives one, for a network of an interface's ip version
    Given 9front's oracle has no ip address of its own, so this runs on Fog alone
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=fogtest ip=10.1.2.3' >/tmp/ndb
      echo 'tcp=rcpu port=17019' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs tcp!127.0.0.1!17019 tcp!fogtest!rcpu 'tcp![10.1.2.3]!1' net!fogtest!1!r
      """
    Then it prints
      """
      /tmp/net/tcp/clone 127.0.0.1!17019

      /tmp/net/tcp/clone 10.1.2.3!17019

      /tmp/net/tcp/clone 10.1.2.3!1

      /tmp/net/tcp/clone 10.1.2.3!1!r

      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs asks dns, in a slave, for a name the database does not hold, and for the name of an address
    Given 9front's oracle has no ip address of its own, so this runs on Fog alone
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=fogtest ip=10.1.2.3' >/tmp/ndb
      ndb/cs -4 -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs tcp!localhost!17019 '!ip=127.0.0.1'
      """
    Then it prints
      """
      /tmp/net/tcp/clone 127.0.0.1!17019

      ptr=1.0.0.127.in-addr.arpa dom=localhost

      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs answers a query of the database with the entry that matches, or ipinfo's attributes
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'ipnet=fognet ip=10.1.0.0 ipmask=255.255.0.0 fs=10.1.0.9' >/tmp/ndb
      echo 'sys=fogtest ip=10.1.2.3' >>/tmp/ndb
      echo '	dom=fogtest.example' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs '!sys=fogtest' '!sys=fogtest ip=*' '!ipinfo ip=10.1.2.3 ipmask fs' >[2=1]
      ndb/csquery /tmp/net/cs '!sys=nobody' '!ipinfo' '!' >[2=1]
      """
    Then it prints
      """
      sys=fogtest ip=10.1.2.3
      dom=fogtest.example

      sys=fogtest ip=10.1.2.3
      dom=fogtest.example

      ipmask=255.255.0.0 fs=10.1.0.9

      translating !sys=nobody: cs: no match
      translating !ipinfo: cs: bad query
      translating !: cs: bad query
      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs's ipinfo looks in each containing network once, at the mask where the address's next bit is set
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'ipnet=fognet ip=10.1.0.0 ipmask=255.255.0.0 fs=10.1.0.9' >/tmp/ndb
      echo 'ipnet=wide ip=10.0.0.0 ipmask=255.0.0.0 fs=10.0.0.9 auth=10.0.0.8' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs '!ipinfo ip=10.1.2.3 fs auth' '!ipinfo ip=10.1.2.3 fs nothing' >[2=1]
      """
    Then it prints
      """
      fs=10.1.0.9 auth=10.0.0.8

      fs=10.1.0.9

      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs parses an address for ipinfo as libip does, and makes up the mask of its class or kind
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'ipnet=v6net ip=2001:db8:: ipmask=/32 fs=v6fs' >/tmp/ndb
      echo 'ipnet=bnet ip=172.16.0.0 ipmask=255.255.0.0 fs=bfs' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      for(a in 10.1.2.3 172.16.1 192.168.1.2 10.1 0x0a.1.2.3 ::1 fe80::1 ff02::1 ff02::1:ff00:1 2001:db8::1 2001:db8:0:0:0:0:0:1 1::2::3 12345::1 1:2:3:4:5:6:7:8:9 ::ffff:1.2.3.4 1:2:3:4:5:6:7:1.2.3.4 1.2.3.4x)
          ndb/csquery /tmp/net/cs '!ipinfo ip='$a' ipmask fs' >[2=1]
      """
    Then it prints
      """
      ipmask=/104

      ipmask=255.255.0.0 fs=bfs

      ipmask=/120

      ipmask=/104

      ipmask=/104

      ipmask=/128

      ipmask=/64

      ipmask=/8

      ipmask=/104

      ipmask=/32 fs=v6fs

      ipmask=/32 fs=v6fs

      translating !ipinfo ip=1::2::3 ipmask fs: cs: no match
      translating !ipinfo ip=12345::1 ipmask fs: cs: no match
      translating !ipinfo ip=1:2:3:4:5:6:7:8:9 ipmask fs: cs: no match
      ipmask=/104

      translating !ipinfo ip=1:2:3:4:5:6:7:1.2.3.4 ipmask fs: cs: no match
      translating !ipinfo ip=1.2.3.4x ipmask fs: cs: no match
      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs gives an address as libip prints it, dotted for v4 and with v6's longest run of zeros elided
    Given 9front's oracle has no ip address of its own, so this runs on Fog alone
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=fogtest ip=10.1.2.3' >/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      for(a in 10.1 172.16.1 012.010.1.2 '[::ffff:1.2.3.4]' 2001:db8:0:0:1:0:0:1 0:0:1:0:0:0:1:0 1:2:3:4:5:6:7:8 1:0:0:2:0:0:0:3 fe80::)
          ndb/csquery /tmp/net/cs 'tcp!'$a'!1' >[2=1]
      ndb/csquery /tmp/net/cs 'tcp!1::2::3!1' 'tcp!12345::1!1' >[2=1]
      """
    Then it prints
      """
      /tmp/net/tcp/clone 10.0.0.1!1

      /tmp/net/tcp/clone 172.16.0.1!1

      /tmp/net/tcp/clone 10.8.1.2!1

      /tmp/net/tcp/clone 1.2.3.4!1

      /tmp/net/tcp/clone 2001:db8::1:0:0:1!1

      /tmp/net/tcp/clone 0:0:1::1:0!1

      /tmp/net/tcp/clone 1:2:3:4:5:6:7:8!1

      /tmp/net/tcp/clone 1:0:0:2::3!1

      /tmp/net/tcp/clone fe80::!1

      translating tcp!1::2::3!1: cs: can't translate address
      translating tcp!12345::1!1: cs: can't translate address
      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs reads the database as libndb does, through the files its database entry names, and again once one changes
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'database=' >/tmp/ndb
      echo '	file=/tmp/ndb2' >>/tmp/ndb
      echo '	file=/tmp/nosuchfile' >>/tmp/ndb
      echo '	file=/tmp/ndb' >>/tmp/ndb
      echo 'sys=x ip=10.0.0.1' >>/tmp/ndb
      echo 'sys=x ip=10.0.0.2 # a comment' >/tmp/ndb2
      echo '# a comment between its lines' >>/tmp/ndb2
      echo '	dom=x.example' >>/tmp/ndb2
      echo 'sys=quoted vendor="a b#c" empty=   bare tab=	x "open=quote' >>/tmp/ndb2
      echo 'sys=long aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa=1' >>/tmp/ndb2
      echo -n 'sys=nonewline ip=10.0.0.9' >>/tmp/ndb2
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs '!sys=x' '!sys=x ip=10.0.0.1' '!sys=quoted' '!sys=long' '!sys=nonewline' >[2=1]
      echo >>/tmp/ndb2
      echo 'sys=late ip=10.0.0.3' >>/tmp/ndb2
      ndb/csquery /tmp/net/cs '!sys=nonewline' '!sys=late' >[2=1]
      """
    Then it prints
      """
      sys=x ip=10.0.0.2
      dom=x.example

      sys=x ip=10.0.0.1

      sys=quoted vendor="a b#c" empty= bare= tab= x= "open=quote

      sys=long aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa=1

      translating !sys=nonewline: cs: no match
      sys=nonewline ip=10.0.0.9

      sys=late ip=10.0.0.3

      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs gives ipinfo's attributes from the line of the address first, once each, and resolves those asked for with @
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=m fs=mfs' >/tmp/ndb
      echo '	ip=10.5.5.5 auth=10.5.5.6' >>/tmp/ndb
      echo 'sys=m2 ip=10.5.5.5 auth=10.5.5.6 fs=nobody' >>/tmp/ndb
      echo 'sys=mfs ip=10.6.6.6' >>/tmp/ndb
      echo '	ip=10.6.6.7' >>/tmp/ndb
      echo 'ipnet=n ip=10.5.0.0 ipmask=255.255.0.0 auth=10.5.5.6 dns=mfs' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs '!ipinfo ip=10.5.5.5 sys fs auth' '!ipinfo ip=10.5.5.5 @fs @dns auth' '!ipinfo ip=10.5.5.5 @auth' '!ipinfo sys=m auth' >[2=1]
      """
    Then it prints
      """
      auth=10.5.5.6 sys=m fs=mfs
      fs=nobody sys=m2

      auth=10.5.5.6 fs=10.6.6.6 fs=10.6.6.7 dns=10.6.6.6 dns=10.6.6.7

      auth=10.5.5.6

      auth=10.5.5.6

      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs gives a telephone number, or the one the database names a system by, for telco
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=office telco=5551234' >/tmp/ndb
      echo 'tcp=9fs port=564 restricted' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs telco!office!1 telco!5559876 telco!office!1!r 'telco!office' 'tcp!*!564' 'tcp!*!9fs' 'tcp!*!1023' 'udp!*!9fs' 'tcp!*!-' 'tcp!*!$x' '[1.2.3.4]' >[2=1]
      """
    Then it prints
      """
      /tmp/net/telco/clone 5551234!1

      /tmp/net/telco/clone 5559876

      /tmp/net/telco/clone 5551234!1!r

      /tmp/net/telco/clone 5551234

      /tmp/net/tcp/clone 564!r

      /tmp/net/tcp/clone 564!r

      /tmp/net/tcp/clone 1023

      translating udp!*!9fs: cs: can't translate service
      translating tcp!*!-: cs: can't translate service
      translating tcp!*!$x: cs: can't translate service
      translating [1.2.3.4]: cs: can't translate service
      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs fails a service or address it cannot translate, and a request too long
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=fogtest ip=10.1.2.3' >/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery -s /tmp/net/cs 'tcp!127.0.0.1!no.such'; ~ $status *errors && echo errors
      ndb/csquery /tmp/net/cs 'tcp!127.0.0.1!no.such' tcp!127.0.0.1!nosuchservice tcp!0123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789!1 >[2=1]
      """
    Then it prints
      """
      errors
      translating tcp!127.0.0.1!no.such: cs: can't translate service
      translating tcp!127.0.0.1!nosuchservice: cs: can't translate service
      translating tcp!0123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789!1: cs: request too long
      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs serves a directory holding only cs, which cannot be removed
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=fogtest ip=10.1.2.3' >/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      unmount /tmp/net
      mount -a /srv/cs_tmp_net /tmp/net
      echo /tmp/net/*
      rm /tmp/net/cs >[2=1]
      """
    Then it prints
      """
      /tmp/net/cs
      rm: /tmp/net/cs: cs: remove permission denied
      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs prints its usage for an option without its value
    When rc runs the script
      """
      ndb/cs -x >[2=1]; ~ $status *usage && echo usage
      ndb/cs -f >[2=1]; ~ $status *usage && echo usage
      """
    Then it prints
      """
      usage: ndb/cs [-46dn] [-f ndb-file] [-x netmtpt]
      usage
      usage: ndb/cs [-46dn] [-f ndb-file] [-x netmtpt]
      usage
      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs takes a service by its name in the database, by its number, or not at all
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'tcp=my-svc port=1234' >/tmp/ndb
      echo 'tcp=low port=1023 restricted' >>/tmp/ndb
      echo 'tcp=high port=1024 restricted' >>/tmp/ndb
      echo 'tcp=9fs port=564 restricted' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs 'tcp!*!my-svc' 'tcp!*!1.2' 'tcp!*!1023' 'tcp!*!1024' 'udp!*!564' 'il!*!564' >[2=1]
      """
    Then it prints
      """
      /tmp/net/tcp/clone 1234

      translating tcp!*!1.2: cs: can't translate service
      /tmp/net/tcp/clone 1023!r

      /tmp/net/tcp/clone 1024

      /tmp/net/udp/clone 564

      /tmp/net/il/clone 564

      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs takes a query's pairs and ipinfo's attributes as genquery and ipinfoquery read them
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=m ip=10.5.5.5 fs=mfs fs=mfs2 dns=:: auth=10.5.5.6' >/tmp/ndb
      echo 'sys=mfs ip=10.6.6.6' >>/tmp/ndb
      echo 'sys=mfs2 ip=10.6.6.8' >>/tmp/ndb
      echo '=x sys=blank' >>/tmp/ndb
      echo 'ipnet=n ip=10.5.0.0 ipmask=255.255.0.0 fs=netfs' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs '!=x' '!sys' '!ipinfo =x sys' '!ipinfo ip=10.5.5.5' '!ipinfo ip=10.5.5.5 fs' '!ipinfo ip=10.5.5.5 @fs sys' '!ipinfo ip=10.5.5.5 @dns @auth' '!ipinfo sys=10.5.5.5 ipmask' >[2=1]
      """
    Then it prints
      """
      =x sys=blank

      translating !sys: cs: bad query
      translating !ipinfo =x sys: cs: no match
      translating !ipinfo ip=10.5.5.5: cs: bad query
      fs=mfs fs=mfs2

      fs=10.6.6.6 fs=10.6.6.8 sys=m

      dns=:: auth=10.5.5.6

      translating !ipinfo sys=10.5.5.5 ipmask: cs: no match
      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs finds the closest network holding an attribute by each network's own mask, or its class's when it has none it can use
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=gw ip=10.16.0.0 smtp=gw' >/tmp/ndb
      echo 'ipnet=a ip=10.16.0.0 ipmask=/12 fs=a' >>/tmp/ndb
      echo 'ipnet=b ip=10.0.0.0 ipmask=/64 fs=b auth=b' >>/tmp/ndb
      echo 'ipnet=c ip=10.0.0.0 ipmask=ffff:: fs=c dns=c' >>/tmp/ndb
      echo 'ipnet=d ip=10.0.0.0 fs=d smtp=d' >>/tmp/ndb
      echo 'ipnet=e ip=172.16.0.0 ipmask=255.255.0.0 fs=e1' >>/tmp/ndb
      echo 'ipnet=e2 ip=172.16.0.0 ipmask=255.255.0.0 fs=e2' >>/tmp/ndb
      echo 'ipnet=f ip=172.16.0.0 ipmask=255.255.255.0 fs=f' >>/tmp/ndb
      echo 'ipnet=all ip=:: ipmask=/0 fs=all' >>/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs '!ipinfo ip=10.20.1.1 fs auth dns smtp ipmask' '!ipinfo ip=10.200.1.1 fs' '!ipinfo ip=172.16.0.9 fs' '!ipinfo ip=172.16.5.9 fs ipmask' '!ipinfo ip=0:1::1 fs' >[2=1]
      """
    Then it prints
      """
      ipmask=/12 fs=a auth=b

      fs=b

      fs=f

      ipmask=255.255.0.0 fs=e1

      fs=all

      """

  @FOG_RC_RUN_233
  Scenario: ndb/cs opens only the files a database entry names, keeping the default file first when it is named first
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'database=' >/tmp/ndb
      echo '	file=/tmp/ndb' >>/tmp/ndb
      echo '	notfile=/tmp/ndb3' >>/tmp/ndb
      echo '	file=/tmp/ndb2' >>/tmp/ndb
      echo 'sys=x ip=10.0.0.1' >>/tmp/ndb
      echo 'sys=x ip=10.0.0.2' >/tmp/ndb2
      echo 'sys=y ip=10.0.0.3' >/tmp/ndb3
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      ndb/csquery /tmp/net/cs '!sys=x' '!sys=y' '!ip=10.0.0.2' >[2=1]
      """
    Then it prints
      """
      sys=x ip=10.0.0.1

      translating !sys=y: cs: no match
      sys=x ip=10.0.0.2

      """

  @FOG_RC_RUN_233
  Scenario: unmount takes a mount by the srv file of the channel it was mounted from
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=x ip=10.0.0.1' >/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      test -e /tmp/net/cs && echo cs is mounted
      unmount /srv/cs_tmp_net /tmp/net
      test -e /tmp/net/cs || echo cs is not
      test -e /tmp/net/tcp && echo tcp still is
      unmount /srv/cs_tmp_net /tmp/net >[2=1]
      """
    Then it prints
      """
      cs is mounted
      cs is not
      tcp still is
      unmount: /tmp/net: not in union
      """

  @FOG_RC_RUN_235
  Scenario: /proc's fd gives a process's dot and, for each open descriptor, its mode, device, qid, iounit, offset and name
    Given 9front's devices and qids are its own, so this runs on Fog alone
    When rc runs the script
      """
      cd /tmp
      echo hello >/tmp/f
      {
          read -c 2 <[0=3] >/dev/null
          cat /proc/$pid/fd
      } <[3]/tmp/f >[4]/dev/null <>[5]/net/tcp/clone
      """
    Then it prints, the store's qid paths shown as P
      """
      /tmp
        0 r  c    0 (0000000000000005 0 00)     0        0 /dev/null
        1 rw |    4 (0000000000000001 0 00)     0       68 #|/data1
        2 rw |    4 (0000000000000001 0 00)     0      130 #|/data1
        3 r  R    0 (P 2 00)     0      130 /tmp/s
        4 r  R    0 (P 2 00)     0        2 /tmp/f
        5 w  c    0 (0000000000000005 0 00)     0        0 /dev/null
        6 rw I    0 (0000000000000006 0 00)     0        0 /net/tcp/clone
      """

  @FOG_RC_RUN_328
  Scenario: /proc's fd gives a descriptor's qid as its open gave it, not as the file's is since
    When rc runs the script
      """
      rm -rf /tmp/qv; mkdir /tmp/qv; cd /tmp/qv
      echo a >f
      ls -q f | awk '{ print "before", $2 }'
      {
          echo b
          echo c
          rc -c 'awk ''$1 == 1 { print "open", $6, $10 >"/fd/2" }'' /proc/$pid/fd'
      } >>f >[2]g
      cat g
      ls -q f | awk '{ print "after", $2 }'
      {
          echo d >[1=3]
          rc -c 'awk ''$1 == 3 { print "created", $6, $10 }'' /proc/$pid/fd'
      } >[3]h
      ls -q h | awk '{ print "now", $2 }'
      """
    Then it prints
      """
      before 2
      open 2 /tmp/qv/f
      after 6
      created 0 /tmp/qv/h
      now 2
      """

  @FOG_RC_RUN_235
  Scenario: aux/listen1's command and a relaying aux/trampoline hold only the descriptors they work with
    Given 9front's devices and qids are its own, so this runs on Fog alone
    When rc runs the script
      """
      fn call {
          {
              n=`{read -c 11 <[0=3]}
              echo -n connect 127.0.0.1!$1 >[1=3]
              cat /net/tcp/$n/data
          } <>[3]/net/tcp/clone
      }
      mkdir -p /tmp/fnet/tcp/0
      echo '10.0.0.1!564' >/tmp/fnet/tcp/0/local
      echo '10.0.0.2!1234' >/tmp/fnet/tcp/0/remote
      echo 'ether OK 10.0.0.2 0011aabbccdd' >/tmp/fnet/arp
      bind /tmp/fnet /net.alt
      echo 'sys=two ip=127.0.0.2 ip=127.0.0.1' >/tmp/ndb
      echo 'tcp=svc1 port=17126' >>/tmp/ndb
      echo 'tcp=svc2 port=17127' >>/tmp/ndb
      echo 'ether=0011aabbccdd trampok' >>/tmp/ndb
      ndb/cs -f /tmp/ndb >/dev/null >[2=1]
      aux/listen1 -1t 'tcp!127.0.0.1!svc1' /bin/rc -c 'cat /proc/$pid/fd' >/dev/null >[2=1] &
      sleep 1
      call 17126
      aux/listen1 -1q 'tcp!127.0.0.1!17129' /bin/rc -c 'cat /proc/$pid/fd' >/dev/null >[2=1] &
      sleep 1
      call 17129
      aux/listen1 -1tq 'tcp!127.0.0.1!svc2' /bin/rc -c 'sleep 3' >/dev/null >[2=1] &
      aux/listen1 -1tq 'tcp!127.0.0.1!17128' /bin/rc -c 'sleep 3' >/dev/null >[2=1] &
      sleep 1
      aux/trampoline -t 5000 -m /net.alt/tcp/0 -a 'tcp!127.0.0.1!17128' 'tcp!two!svc2' &
      sleep 1
      for(p in /proc/*){
          a=`{cat $p/args}
          ~ $a(1) aux/trampoline && {
              ifs='
      '{ lines=`{cat $p/fd} }
              for(l in $lines){ w=`{echo $l}; echo $w(1-3) }
          }
      }
      """
    Then it prints
      """
      /
        0 rw I    0 (0000000000000027 0 00)     0        2 /net/tcp/2/data
        1 rw I    0 (0000000000000027 0 00)     0       71 /net/tcp/2/data
        2 w  c    0 (0000000000000005 0 00)     0      100 /dev/null
        3 r  p    0 (00000000000000ab 0 00)     0      203 /proc/21/fd
      /
        0 rw I    0 (0000000000000027 0 00)     0        2 /net/tcp/2/data
        1 rw I    0 (0000000000000027 0 00)     0       71 /net/tcp/2/data
        2 w  c    0 (0000000000000005 0 00)     0        0 /dev/null
        3 r  p    0 (00000000000000d3 0 00)     0      203 /proc/26/fd
      /
      0 r c
      1 rw |
      2 rw |
      5 rw I
      6 rw I
      """

  @FOG_RC_RUN_234
  Scenario: dial asks the cs on /net to translate the names it is given
    Given 9front's oracle has no route to its loopback, so this runs on Fog alone
    When rc runs the script
      """
      echo 'sys=here ip=127.0.0.1' >/tmp/ndb
      echo 'tcp=fogecho port=17102' >>/tmp/ndb
      ndb/cs -f /tmp/ndb >/dev/null >[2=1]
      aux/listen1 -1tq 'tcp!127.0.0.1!17102' /bin/echo hello through cs &
      sleep 1
      {sleep 2} | aux/trampoline tcp!here!fogecho
      """
    Then it prints
      """
      hello through cs
      """

  @FOG_RC_RUN_234
  Scenario: ndb/csquery asks /net/cs when it is given no file, and an empty line is an empty address
    Given 9front's oracle has its own cs on /net, so this runs on Fog alone
    When rc runs the script
      """
      echo 'sys=x ip=10.0.0.1' >/tmp/ndb
      ndb/cs -f /tmp/ndb >/dev/null >[2=1]
      {echo; echo 'tcp!*!1'} | ndb/csquery >[2]/dev/null
      """
    Then it prints
      """
      /net/tcp/clone 1

      """

  @FOG_RC_RUN_234
  Scenario: ndb/csquery reads its addresses from its input after a prompt, and prints its usage
    When rc runs the script
      """
      mkdir -p /tmp/net
      bind '#I' /tmp/net
      echo 'sys=fogtest ip=10.1.2.3' >/tmp/ndb
      ndb/cs -x /tmp/net -f /tmp/ndb >/dev/null >[2=1]
      echo 'tcp!*!1' | ndb/csquery /tmp/net/cs >[2]/dev/null
      prompt=`{ndb/csquery /tmp/net/cs </dev/null >[2=1]}
      echo $#prompt $prompt
      ndb/csquery -z >[2=1]; ~ $status *usage && echo usage
      ndb/csquery '#I/nothing' tcp!fogtest!1 >[2=1]
      """
    Then it prints
      """
      /tmp/net/tcp/clone 1

      1 >
      usage: ndb/csquery [/net/cs [addr...]]
      usage
      ndb/csquery: cannot open #I/nothing: file does not exist: '#I/nothing'
      """

  @FOG_RC_RUN_239
  Scenario: . reads a script from <{} in the shell itself, after the input it was started from is read
    When rc runs the script
      """
      . <{echo 'x=(from a pipe)'}
      echo $x
      rc -c '. <{echo echo read by -c}; read <{echo and by a redirection}'
      """
    Then it prints
      """
      from a pipe
      read by -c
      and by a redirection
      """

  @FOG_RC_RUN_240
  Scenario: pwd prints the name of the working directory
    When rc runs the script
      """
      cd /tmp; pwd
      cd /; pwd
      """
    Then it prints
      """
      /tmp
      /
      """

  @FOG_RC_RUN_241
  Scenario: secuser makes an account, keeping H(password)^-1 mod p for PAK and an expiry a year on
    Given the clock reads 1700000000
    And the console is typed "secretpw\nsecretpw\n\n\n\n\n"
    When rc runs the script
      """
      auth/secuser glenda </dev/cons
      cat /adm/secstore/who/glenda
      test -d /adm/secstore/store/glenda && echo its store is made
      """
    Then it prints
      """
      new account (because /adm/secstore/glenda accounts glenda and FICTITIOUS do not exist)
      expires [DDMMYYYY, default = 13112024]: Enabled or Disabled [default Enabled]: require STA? [default no]: comments [default = ]: change written
      exp	1731536000
      PAK-Hi	hOaEPUy9zkWLWGWGLvdWIueeQw49POlvKUdOe4LlGVdNwwcdCh3LdRnAMnUf4y+FOosIGyfTSjJpJCTQOQVfsSgNWkXXGlChgCakzJPctlRDjOCjB1RKvkeRZfwqMxMjlrRX2g41QGl6wR2C1EiaGgBqgJ8TORplC1GsLnyJi6E=
      its store is made
      """

  @FOG_RC_RUN_242
  Scenario: secuser edits an account, asking again for a date it cannot take and an answer it does not know
    Given the clock reads 1700000000
    And the console is typed "secretpw\nsecretpw\n\n\n\n\n\n1234\n32012030\n01132030\n01011960\n01012030\nx\nD\ny\nhi\n"
    When rc runs the script
      """
      auth/secuser glenda </dev/cons >/dev/null
      auth/secuser glenda </dev/cons
      cat /adm/secstore/who/glenda
      """
    Then it prints
      """
      expires [DDMMYYYY, default = 13112024]: !bad date format: 1234
      expires [DDMMYYYY, default = 13112024]: !bad day of month: 32
      expires [DDMMYYYY, default = 13112024]: !bad month: 13
      expires [DDMMYYYY, default = 13112024]: !bad year: 1960
      expires [DDMMYYYY, default = 13112024]: Enabled or Disabled [default Enabled]: Enabled or Disabled [default Enabled]: require STA? [default no]: comments [default = ]: change written
      exp	1893542399
      DISABLED
      STA
      other	hi
      PAK-Hi	hOaEPUy9zkWLWGWGLvdWIueeQw49POlvKUdOe4LlGVdNwwcdCh3LdRnAMnUf4y+FOosIGyfTSjJpJCTQOQVfsSgNWkXXGlChgCakzJPctlRDjOCjB1RKvkeRZfwqMxMjlrRX2g41QGl6wR2C1EiaGgBqgJ8TORplC1GsLnyJi6E=
      """

  @FOG_RC_RUN_243
  Scenario: secstore puts a file in secstored's store and gets it back, logging in with PAK
    Given the clock reads 1700000000
    And the console is typed "secretpw\nsecretpw\n\n\n\n\n"
    When rc runs the script
      """
      auth/secuser glenda </dev/cons >/dev/null
      auth/secstored -s tcp!127.0.0.1!17356 >/dev/null >[2=1]
      tries=(); while(! ~ `{cat /net/tcp/*/local >[2]/dev/null} *!17356*){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      cd /tmp; echo hello there >notes
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17356 -u glenda -p notes
      tries=(); while(! test -s /adm/secstore/store/glenda/notes){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      rm notes
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17356 -u glenda -g notes; cat notes
      echo secretpw | auth/secstore -iv -s tcp!127.0.0.1!17356 -u glenda -G notes
      x=`{echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17356 -u glenda -g . >[2]/dev/null}
      echo $x(1-7) and $#x words
      """
    Then it prints
      """
      secstore
      secstore: saved 12 bytes
      secstore
      hello there
      dialing tcp!127.0.0.1!17356
      foxtrot
      secstore
      get notes
      hello there
      notes 44 Nov 14 22:13:20 GMT 2023 and 8 words
      """

  @FOG_RC_RUN_244
  Scenario: secstore is refused a wrong password, which secstored counts against the account, and a user with no account
    Given the clock reads 1700000000
    And the console is typed "secretpw\nsecretpw\n\n\n\n\n"
    When rc runs the script
      """
      auth/secuser glenda </dev/cons >/dev/null
      auth/secstored -s tcp!127.0.0.1!17357 >/dev/null >[2=1]
      tries=(); while(! ~ `{cat /net/tcp/*/local >[2]/dev/null} *!17357*){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      echo wrongpw | auth/secstore -i -s tcp!127.0.0.1!17357 -u glenda -G notes
      ~ $status *'invalid password on standard input' && echo refused
      tries=(); while(! ~ `{cat /adm/secstore/who/glenda} *failed*){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      cat /adm/secstore/who/glenda
      echo anything | auth/secstore -i -s tcp!127.0.0.1!17357 -u nobody -G notes
      ~ $status *'invalid password on standard input' && echo refused
      """
    Then it prints
      """
      refused
      exp	1731536000
      failed	1
      PAK-Hi	hOaEPUy9zkWLWGWGLvdWIueeQw49POlvKUdOe4LlGVdNwwcdCh3LdRnAMnUf4y+FOosIGyfTSjJpJCTQOQVfsSgNWkXXGlChgCakzJPctlRDjOCjB1RKvkeRZfwqMxMjlrRX2g41QGl6wR2C1EiaGgBqgJ8TORplC1GsLnyJi6E=
      auth/secstore: error: accounts nobody and FICTITIOUS do not exist
      refused
      """

  @FOG_RC_RUN_245
  Scenario: secstore removes a file, and fails a file the store does not have and a name with a slash
    Given the clock reads 1700000000
    And the console is typed "secretpw\nsecretpw\n\n\n\n\n"
    When rc runs the script
      """
      auth/secuser glenda </dev/cons >/dev/null
      auth/secstored -s tcp!127.0.0.1!17358 >/dev/null >[2=1]
      tries=(); while(! ~ `{cat /net/tcp/*/local >[2]/dev/null} *!17358*){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      cd /tmp; echo hello there >notes
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17358 -u glenda -p notes
      tries=(); while(! test -s /adm/secstore/store/glenda/notes){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17358 -u glenda -r notes
      while(test -e /adm/secstore/store/glenda/notes) sleep 0.1
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17358 -u glenda -G notes
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17358 -u glenda -r a/b
      """
    Then it prints
      """
      secstore
      secstore: saved 12 bytes
      secstore
      secstore
      secstore: remote file notes does not exist
      auth/secstore: cmd failed
      secstore
      secstore: simple filenames, not paths like a/b
      auth/secstore: cmd failed
      """

  @FOG_RC_RUN_246
  Scenario: aescbc encrypts and decrypts its own format, and decrypts a file secstore stored
    Given the clock reads 1700000000
    And the console is typed "secretpw\nsecretpw\n\n\n\n\n"
    When rc runs the script
      """
      auth/secuser glenda </dev/cons >/dev/null
      auth/secstored -s tcp!127.0.0.1!17359 >/dev/null >[2=1]
      tries=(); while(! ~ `{cat /net/tcp/*/local >[2]/dev/null} *!17359*){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      cd /tmp; echo hello there >clear
      echo key |[3=1] auth/aescbc -i -e <clear >c.aes
      echo key |[3=1] auth/aescbc -i -d <c.aes
      echo wrongkey |[3=1] auth/aescbc -i -d <c.aes >/dev/null
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17359 -u glenda -p clear >[2]/dev/null
      tries=(); while(! test -s /adm/secstore/store/glenda/clear){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      echo secretpw |[3=1] auth/aescbc -i -d </adm/secstore/store/glenda/clear
      auth/aescbc -x x
      """
    Then it prints
      """
      hello there
      auth/aescbc: decrypted file failed to authenticate
      hello there
      usage: auth/aescbc -d < cipher.aes > clear.txt
         or: auth/aescbc -e < clear.txt > cipher.aes
      """

  @FOG_RC_RUN_247
  Scenario: secstored refuses a disabled account and an expired one
    Given the clock reads 1700000000
    And the console is typed "secretpw\nsecretpw\n\n\n\n\n"
    When rc runs the script
      """
      auth/secuser glenda </dev/cons >/dev/null
      auth/secstored -s tcp!127.0.0.1!17360 >/dev/null >[2=1]
      tries=(); while(! ~ `{cat /net/tcp/*/local >[2]/dev/null} *!17360*){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      echo DISABLED >>/adm/secstore/who/glenda
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17360 -u glenda -G notes
      echo 'exp 1700000000' >/adm/secstore/who/glenda
      echo 'PAK-Hi hOaEPUy9zkWLWGWGLvdWIueeQw49POlvKUdOe4LlGVdNwwcdCh3LdRnAMnUf4y+FOosIGyfTSjJpJCTQOQVfsSgNWkXXGlChgCakzJPctlRDjOCjB1RKvkeRZfwqMxMjlrRX2g41QGl6wR2C1EiaGgBqgJ8TORplC1GsLnyJi6E=' >>/adm/secstore/who/glenda
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17360 -u glenda -G notes
      """
    Then it prints
      """
      auth/secstore: error: account glenda disabled
      auth/secstore: error: account glenda expired at Tue Nov 14 22:13:20 GMT 2023
      """

  @FOG_RC_RUN_248
  Scenario: secstore -c changes the password, encrypting each stored file again under the new one
    Given the clock reads 1700000000
    And the console is typed "secretpw\nsecretpw\n\n\n\n\nsecretpw\nshort\nnewsecretpw\nnewsecretpw\n"
    When rc runs the script
      """
      auth/secuser glenda </dev/cons >/dev/null
      auth/secstored -s tcp!127.0.0.1!17361 >/dev/null >[2=1]
      tries=(); while(! ~ `{cat /net/tcp/*/local >[2]/dev/null} *!17361*){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      cd /tmp; echo hello there >notes
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17361 -u glenda -p notes >[2]/dev/null
      tries=(); while(! test -s /adm/secstore/store/glenda/notes){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      auth/secstore -c -s tcp!127.0.0.1!17361 -u glenda
      echo newsecretpw | auth/secstore -i -s tcp!127.0.0.1!17361 -u glenda -G notes
      echo secretpw | auth/secstore -i -s tcp!127.0.0.1!17361 -u glenda -G notes
      ~ $status *'invalid password on standard input' && echo the old one is refused
      tries=(); while(! ~ `{cat /adm/secstore/who/glenda} *failed*){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      cat /adm/secstore/who/glenda
      """
    Then it prints
      """
      secstore
      !password must be at least 7 characters
      secstore: reencrypting 'notes'
      secstore: saved 12 bytes
      secstore
      hello there
      the old one is refused
      exp	1731536000
      failed	1
      PAK-Hi	n7W0PNsELxoAiQZEU0eD6niuklDDg5Z5u996M6ZCBFpcDet/i/d49YXTyWe71ZPLphJdQfmZfmQPN5gX7fYcXIx4Bf94/8x78Kp/k7ejzb6+GqdEeoP98RHm4DgLJciQ01bXLeGAF29cmOR2rmlG3gpOK5dHdELEiv+xkdYVirc=
      """

  @FOG_RC_RUN_249
  Scenario: secstored -R asks for a SecurID step, which with no RADIUS server to ask it refuses
    Given the clock reads 1700000000
    And the console is typed "secretpw\nsecretpw\n\n\n\n\n"
    When rc runs the script
      """
      auth/secuser glenda </dev/cons >/dev/null
      auth/secstored -R -s tcp!127.0.0.1!17362 >/dev/null >[2=1]
      tries=(); while(! ~ `{cat /net/tcp/*/local >[2]/dev/null} *!17362*){ if(~ $#tries 300) exit 'never came'; tries=($tries 1); sleep 0.1 }
      {echo secretpw; echo 1234567890} | auth/secstore -i -s tcp!127.0.0.1!17362 -u glenda -G notes
      echo -n secretpw | auth/secstore -i -s tcp!127.0.0.1!17362 -u glenda -G notes
      ~ $status *'missing PIN+SecureID on standard input' && echo no PIN
      """
    Then it prints
      """
      secstore
      secstore: connection read error
      auth/secstore: authentication failed
      secstore
      no PIN
      """

  @FOG_RC_RUN_250
  Scenario: secstore, secstored and secuser print their usage, and secstore takes no files with -c
    When rc runs the script
      """
      auth/secstore x; ~ $status *usage && echo usage
      auth/secstore -c -G x; ~ $status *usage && echo usage
      auth/secstored -z; ~ $status *usage && echo usage
      auth/secuser; ~ $status *usage && echo usage
      """
    Then it prints
      """
      usage: secstore [-cinv] [-[gG] getfile] [-p putfile] [-r rmfile] [-s tcp!server!5356] [-u user]
      usage
      secstore: Get, put, and remove invalid with password change.
      usage
      usage: secstored [-R] [-S servername] [-s tcp!*!5356] [-v] [-x netmtpt]
      usage
      usage: secuser [-v] <user>
      usage
      """

  @FOG_RC_RUN_251
  Scenario: An interactive dot closes its input at its end, after a command an error stopped with its redirections
    When rc runs the script
      """
      echo '{shift 9} >[4=]' >/tmp/d1
      echo '{shift 9} >[4]/tmp/o' >/tmp/d2
      . -i /tmp/d1 >[2]/dev/null
      echo /fd/*
      . -i /tmp/d2 >[2]/dev/null
      echo /fd/*
      """
    Then it prints
      """
      % % /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl /fd/4 /fd/4ctl
      % % /fd/0 /fd/0ctl /fd/1 /fd/1ctl /fd/2 /fd/2ctl /fd/3 /fd/3ctl /fd/4 /fd/4ctl
      """

  @FOG_RC_RUN_252
  Scenario: ls lists a directory's entries sorted, or each file named, quoted as rc quotes
    When rc runs the script
      """
      mkdir /tmp/l /tmp/l/d
      echo >/tmp/l/b; echo >/tmp/l/'a b'; echo >/tmp/l/c
      cd /tmp/l
      ls
      ls -r
      ls -Q
      ls -F
      ls -p /tmp/l
      ls /tmp/l/d /tmp/l/c /tmp//l/b
      ls -d /tmp/l/ d /
      ls /nonesuch c
      ~ $status 'ls '[0-9]*': errors' && echo errors status
      ls -z
      ~ $status 'ls '[0-9]*': usage' && echo usage status
      fn mode { x=`{ls -l $1}; echo $x(1) }
      >m; chmod 124 m; mode m; chmod 0 m; mode m
      ls /nonesuch /nonesuch2
      ~ $status 'ls '[0-9]*': errors' && echo errors status
      ls c && echo ok
      mkdir e e2; echo >e/y; echo >e2/a; echo >z
      ls z e
      ls e c
      ls e && echo ok
      ls e e2
      """
    Then it prints
      """
      'a b'
      b
      c
      d
      d
      c
      b
      'a b'
      a b
      b
      c
      d
      'a b'
      b
      c
      d/
      'a b'
      b
      c
      d
      /tmp/l/b
      /tmp/l/c
      /
      /tmp/l
      d
      ls: /nonesuch: file does not exist: '/nonesuch'
      c
      errors status
      usage: ls [-dlmnpqrstuFQT] [file ...]
      usage status
      ----x-w-r--
      -----------
      ls: /nonesuch: file does not exist: '/nonesuch'
      ls: /nonesuch2: file does not exist: '/nonesuch2'
      errors status
      c
      ok
      z
      e/y
      e/y
      c
      e/y
      ok
      e/y
      e2/a
      """

  @FOG_RC_RUN_253
  Scenario: ls -l gives each file's mode, device, owners, length and time, with the year for one six months old
    Given the clock reads 1000000000
    And "/tmp/a" holds "x"
    And the clock moves on by 17280000 seconds
    And "/tmp/b" holds "hello world"
    When rc runs the script
      """
      >/tmp/c
      s=x
      for(i in 1 2 3 4 5 6 7 8 9 10 11 12 13 14) s=$s^$s
      echo -n $s >/tmp/big
      for(i in 1 2 3 4 5 6 7 8 9 10 11) echo >>/env/v
      cd /tmp
      ls -l a b c
      ls -lu a
      ls -s a big c
      ls -m a b
      ls -T a
      ls -q /env/home /env/v
      ls -t a b c
      ls -tr a b c
      ls -n c b a
      ls -lt /tmp/c /dev/null
      ls -l /srv
      cat a >/dev/null
      ls -lu a
      ls -t a b
      ls -tu a b
      """
    Then it prints
      """
      --rwxrwxr-x R 0 glenda glenda  1 Sep  9  2001 a
      --rwxrwxr-x R 0 glenda glenda 11 Mar 28 01:46 b
      --rw-rw-rw- R 0 glenda glenda  0 Mar 28 01:46 c
      --rwxrwxr-x R 0 glenda glenda 1 Sep  9  2001 a
       1 a
      16 big
       0 c
      [glenda] a
      [glenda] b
      - a
      (0000000000000005  2 00) /env/home
      (000000000000000e 22 00) /env/v
      b
      c
      a
      a
      c
      b
      c
      b
      a
      --rw-rw-rw- R 0 glenda glenda 0 Mar 28 01:46 /tmp/c
      --rw-rw-rw- c 0 glenda glenda 0 Jan  1  1970 /dev/null
      --r--r--r-- s 0 glenda glenda 0 Jan  1  1970 /srv/clone
      --rw-rw-rw- s 0 glenda glenda 0 Jan  1  1970 /srv/mntexport
      --rw-rw-rw- s 0 glenda glenda 0 Jan  1  1970 /srv/slashmnt
      --rw-rw-rw- s 0 glenda glenda 0 Jan  1  1970 /srv/slashn
      --rwxrwxr-x R 0 glenda glenda 1 Mar 28 01:46 a
      b
      a
      a
      b
      """

  @FOG_RC_RUN_278
  Scenario: ls -l pads each column to its widest, of devices, owners, groups and muids, and names the root's entries from it
    Given the clock reads 1000000000
    When rc runs the script
      """
      for(i in 1 2 3 4 5 6 7 8 9 10 11 12) { mkdir /tmp/m$i; mount /srv/slashn /tmp/m$i }
      fn shown { sed 's/[A-Z][a-z][a-z]  *[0-9][0-9]*  *[0-9:][0-9:]* //; s/[0-9]/D/g' }
      ls -ld /tmp/m12 /mnt/exportfs /net/tcp | shown
      ls -ldm /mnt/exportfs /net/tcp /dev/null | shown
      ls / | sed 2q
      """
    Then it prints
      """
      d-r-xr-xr-x M  D sys     sys     D /mnt/exportfs
      d-r-xr-xr-x I  D network network D /net/tcp
      d-r-xr-xr-x M DD sys     sys     D /tmp/mDD
      [glenda]  --rw-rw-rw- c D glenda  glenda  D /dev/null
      ['']        d-r-xr-xr-x M D sys     sys     D /mnt/exportfs
      [network] d-r-xr-xr-x I D network network D /net/tcp
      /adm
      /bin
      """

  @FOG_RC_RUN_330
  Scenario: chgrp sets each file's group, or with -u or -o its owner, and says which it cannot change
    When rc runs the script
      """
      rm -rf /tmp/cg; mkdir /tmp/cg; cd /tmp/cg
      >f
      fn owners { x=`{ls -l $1}; echo $x(4) $x(5) }
      chgrp glenda f && echo changed
      owners f
      chgrp -u glenda f && chgrp -o glenda f && chgrp -uo glenda f && echo changed again
      owners f
      chgrp glenda /nonesuch f
      ~ $status 'chgrp '[0-9]*': can''t wstat' && echo wstat status
      chgrp -u glenda /nonesuch
      ~ $status 'chgrp '[0-9]*': can''t wstat' && echo wstat status again
      chgrp
      ~ $status 'chgrp '[0-9]*': usage' && echo usage status
      chgrp -x glenda f
      ~ $status 'chgrp '[0-9]*': usage' && echo usage again
      chgrp glenda && echo no files
      """
    Then it prints
      """
      changed
      glenda glenda
      changed again
      glenda glenda
      chgrp: can't wstat /nonesuch: file does not exist: '/nonesuch'
      wstat status
      chgrp: can't wstat /nonesuch: file does not exist: '/nonesuch'
      wstat status again
      usage: chgrp [ -uo ] group file ....
      usage status
      usage: chgrp [ -uo ] group file ....
      usage again
      no files
      """

  @FOG_RC_RUN_254
  Scenario: chmod sets a mode in octal or by who, op and permissions, and says which it cannot take
    When rc runs the script
      """
      rm -rf /tmp/cm; mkdir /tmp/cm; cd /tmp/cm
      >f
      chmod 755 f; ls -F f
      chmod a-x f; ls -F f
      chmod u+x f; ls -F f
      chmod -x f; ls -F f
      chmod 'go=rx' f; ls -F f
      chmod o-x f; ls -F f
      chmod g-x f; ls -F f
      chmod +t f; ls -T f
      chmod -t f; ls -T f
      chmod 600 f; chmod '=rw' f; chmod +rwxalt f; ls -FT f
      chmod z f
      ~ $status 'chmod '[0-9]*': mode' && echo mode status
      chmod u f
      chmod u%x f
      chmod u+q f
      chmod 644 /nonesuch f
      echo $status
      chmod 644
      ~ $status 'chmod '[0-9]*': usage' && echo usage status
      fn mode { x=`{ls -l $1}; echo $x(1) }
      chmod 000 f; chmod +rrwwxxaallt f; mode f; ls -T f
      chmod 600 f; chmod uu+x f; mode f
      chmod 640 f; chmod 'go=r' f; mode f
      chmod u-w f; mode f
      chmod a+w f; mode f
      chmod '=x' f; mode f
      """
    Then it prints
      """
      f*
      f
      f*
      f
      f*
      f*
      f
      t f
      - f
      t f*
      chmod: bad mode: z
      mode status
      chmod: bad mode: u
      chmod: bad mode: u%x
      chmod: bad mode: u+q
      chmod: can't stat /nonesuch: file does not exist: '/nonesuch'

      usage: chmod 0777 file ... or chmod [who]op[rwxalt] file ...
      usage status
      alrwxrwxrwx
      t f
      alrwx------
      --rw-r--r--
      --r--r--r--
      --rw-rw-rw-
      ----x--x--x
      """

  @FOG_RC_RUN_255
  Scenario: touch sets a file's time to now or the time given, making it unless told not to
    When rc runs the script
      """
      mkdir /tmp/tc; cd /tmp/tc
      touch -t 1000 old
      touch -t 0x7d0 new
      ls -t old new
      touch -t 3000 old; ls -t old new
      touch new; ls -t old new
      touch -c /none
      ~ $status 'touch '[0-9]*': touch' && echo touch status
      touch /nonesuch/f
      touch -t 12x f
      ~ $status 'touch '[0-9]*': usage' && echo usage status
      touch -t '' f
      touch -t
      touch -z f
      touch
      touch -c old && echo status empty
      touch /dev/null
      touch /nonesuch/a /nonesuch/b
      ~ $status 'touch '[0-9]*': touch' && echo touch status
      """
    Then it prints
      """
      new
      old
      old
      new
      new
      old
      touch: /none: cannot wstat: file does not exist: '/none'
      touch status
      touch: /nonesuch/f: cannot create: file does not exist: '/nonesuch'
      usage: touch [-c] [-t time] files
      usage status
      usage: touch [-c] [-t time] files
      usage: touch [-c] [-t time] files
      usage: touch [-c] [-t time] files
      usage: touch [-c] [-t time] files
      status empty
      touch: /dev/null: cannot create: file already exists: '/dev/null'
      touch: /nonesuch/a: cannot create: file does not exist: '/nonesuch'
      touch: /nonesuch/b: cannot create: file does not exist: '/nonesuch'
      touch status
      """

  @FOG_RC_RUN_256
  Scenario: ls -l shows append-only and exclusive files, and the year for a time more than a day ahead
    Given the clock reads 1000000000
    When rc runs the script
      """
      >/tmp/f
      chmod 640 /tmp/f; ls -l /tmp/f
      chmod +al /tmp/f; ls -l /tmp/f
      chmod -a /tmp/f; ls -l /tmp/f
      for(t in 984448000 984447999 1000086400 1000086401 1100000000){
          touch -t $t /tmp/f; ls -l /tmp/f
      }
      """
    Then it prints
      """
      --rw-r----- R 0 glenda glenda 0 Sep  9 01:46 /tmp/f
      alrw-r----- R 0 glenda glenda 0 Sep  9 01:46 /tmp/f
      -lrw-r----- R 0 glenda glenda 0 Sep  9 01:46 /tmp/f
      -lrw-r----- R 0 glenda glenda 0 Mar 13 01:46 /tmp/f
      -lrw-r----- R 0 glenda glenda 0 Mar 13  2001 /tmp/f
      -lrw-r----- R 0 glenda glenda 0 Sep 10 01:46 /tmp/f
      -lrw-r----- R 0 glenda glenda 0 Sep 10  2001 /tmp/f
      -lrw-r----- R 0 glenda glenda 0 Nov  9  2004 /tmp/f
      """

  @FOG_RC_RUN_257
  Scenario: wc counts lines, words, runes, bad runes and bytes, of each file and in all
    When rc runs the script
      """
      mkdir /tmp/wc; cd /tmp/wc
      echo 'one two  three
      four' >a
      echo -n 'é 日𝄞' >b
      >c
      wc a
      wc a b c
      wc -l a
      wc -w a
      wc -r b
      wc -c b
      wc -b b
      wc -lwrbc b
      wc <a
      wc a /nonesuch
      ~ $status 'wc '[0-9]*': can''t open' && echo can''t open status
      wc -z
      ~ $status 'wc '[0-9]*': usage' && echo usage status
      wc <[0=]
      """
    Then it prints
      """
            2       4      20 a
            2       4      20 a
            0       2      10 b
            0       0       0 c
            2       6      30 total
            2 a
            4 a
            4 b
           10 b
            0 b
            0       2       4       0      10 b
            2       4      20
            2       4      20 a
      /nonesuch: file does not exist: '/nonesuch'
            2       4      20 total
      cant open status
      usage: wc [-lwrbc] [file ...]
      usage status
      fd out of range or not open
            0       0       0
      """

  @FOG_RC_RUN_258
  Scenario: wc counts a byte that begins no rune, or a rune left unfinished, as a bad rune
    When rc runs the script, its \x escapes bytes
      """
      wc -lwrbc <<'!'
      a\x80b \xC3 \xE6\x97 \xF0\x9D\x84 \xF8 \xC3\xC3\xA9 \xE6\x97\xA5\xF0\x9D\x84\x9E\xC3
      !
      wc -lwrbc <<'!'
      \x80\xF0\x9D\x84\x9Ex\xE6\x97\xA5\xE6\x97
      \xF0\x9D\x84\x09
      !
      read -c 3 <<'!' | wc -lwrbc
      x\xF0\x9D
      !
      echo -n '\x7F' | wc -lwrbc
      wc -lwrbc <<'!'
      \xC2\x80
      !
      wc -lwrbc <<'!'
      \xC2\xBF
      !
      wc -lwrbc <<'!'
      \xC0\x80
      !
      wc -lwrbc <<'!'
      \xDF\xBF
      !
      wc -lwrbc <<'!'
      \xBF
      !
      wc -lwrbc <<'!'
      \xE0\x80\x80
      !
      wc -lwrbc <<'!'
      \xEF\xBF\xBF
      !
      wc -lwrbc <<'!'
      \xF0\x80\x80\x80
      !
      wc -lwrbc <<'!'
      \xF7\xBF\xBF\xBF
      !
      wc -lwrbc <<'!'
      \xF8
      !
      wc -lwrbc <<'!'
      \xC1\x80
      !
      wc -lwrbc <<'!'
      \xE0\xC0
      !
      wc -lwrbc <<'!'
      \xC2\xC0
      !
      """
    Then it prints
      """
            1       7      19       7      28
            2       2       9       3      17
            0       1       2       1       3
            0       1       1       0       1
            1       1       2       0       3
            1       1       2       0       3
            1       1       2       0       3
            1       1       2       0       3
            1       1       2       1       2
            1       1       2       0       4
            1       1       2       0       4
            1       1       2       0       5
            1       1       2       0       5
            1       1       2       1       2
            1       1       2       0       3
            1       1       3       2       3
            1       1       3       2       3
      """

  @FOG_RC_RUN_259
  Scenario: cp copies a file to another or files into a directory, keeping the mode, and with -x the time
    When rc runs the script
      """
      rm -rf /tmp/cp; mkdir /tmp/cp /tmp/cp/d; cd /tmp/cp
      echo hello >a
      cp a b; cat b
      cp a b d; ls d
      chmod 755 a; cp a x; ls -F x
      touch -t 1000 a; cp -x a y; ls -t y b
      cp -g a g; cat g
      cp a b c
      ~ $status 'cp '[0-9]*': bad usage' && echo bad usage status
      cp a a
      ~ $status 'cp '[0-9]*': errors' && echo errors status
      cp d e
      ~ $status 'cp '[0-9]*': errors' && echo errors status
      cp /nonesuch e
      cp a /nonesuch/x
      cp a
      ~ $status 'cp '[0-9]*': usage' && echo usage status
      cp -z a b
      cp a b2 && echo copied
      """
    Then it prints
      """
      hello
      d/a
      d/b
      x*
      b
      y
      hello
      cp: c not a directory
      bad usage status
      cp: a and a are the same file
      errors status
      cp: d is a directory
      errors status
      cp: can't stat /nonesuch: file does not exist: '/nonesuch'
      cp: can't create /nonesuch/x: file does not exist: '/nonesuch'
      usage:	cp [-gux] fromfile tofile
      	cp [-x] fromfile ... todir
      usage status
      usage:	cp [-gux] fromfile tofile
      	cp [-x] fromfile ... todir
      copied
      """

  @FOG_RC_RUN_260
  Scenario: mv renames a file in its directory, and copies one elsewhere, replacing what it moves onto
    When rc runs the script
      """
      mkdir /tmp/mv /tmp/mv/d; cd /tmp/mv
      echo one >a; mv a b; ls; cat b
      echo two >c; mv c b; cat b
      mv b d; ls d
      mv d e; ls
      mv e/b .; ls
      mv b b
      ~ $status 'mv '[0-9]*': failure' && echo failure status
      mv x y z
      ~ $status 'mv '[0-9]*': bad usage' && echo bad usage status
      mv /nonesuch q
      mv e /tmp/mv/nonesuch/x
      mv b /nonesuch/x
      mv / /tmp/mv/b e
      mv b
      ~ $status 'mv '[0-9]*': bad usage' && echo bad usage status
      mkdir /tmp/mvf /tmp/mvf/d /tmp/mvf/p /tmp/mvf/p/s; cd /tmp/mvf
      echo one >a; mv a a2 && echo moved
      cd d; mv .. x; cd ..
      echo c >c; echo b >b
      x=`{ls -q c}; mv c b; y=`{ls -q b}; ~ $x(1) $y(1) && echo renamed
      cat b
      a=aaaaaaaaaaaaaaaa
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      t=`{echo $a | sed 's/.............$//'}
      mv b /nonesuch/$t/y >[2=1] | sed 's/aaaa*/LONG/g'
      mv b /nonesuch/$t^a/y >[2=1] | sed 's/aaaa*/LONG/g'
      echo x >p/f; echo y >p/g; chmod 555 p
      mv p/s p/t
      mv p/f p/h
      mv p/f d/f
      mv p/f p/g
      ~ $status 'mv '[0-9]*': mv' && echo mv status
      chmod 0 d/f; mv d/f q
      chmod 644 d/f
      echo old >d/t; chmod +a d/t; echo new >s; mv s d/t; cat d/t
      touch -t 2000000000 m; touch n; mv m d/m; ls -t n d/m
      mkdir u1 u2; echo a >u1/x; echo b >u2/x; echo c >u1/y; bind -a u2 u1; mv u1/y u1/x; cat u1/x; unmount u2 u1; ls u2; cat u1/x
      """
    Then it prints
      """
      b
      d
      one
      two
      d/b
      e
      b
      e
      mv: b and ./b are the same
      failure status
      mv: z not a directory
      bad usage status
      mv: can't stat /nonesuch: file does not exist: '/nonesuch'
      mv: e is a directory, not copied to /tmp/mv/nonesuch/x
      mv: can't create /nonesuch/x: file does not exist: '/nonesuch'
      mv: null last name element moving /
      usage: mv fromfile tofile
      	  mv fromfile ... todir
      bad usage status
      moved
      mv: .. is a directory, not copied to ./x
      renamed
      c
      mv: can't create /nonesuch/LONG/y: file does not exist: '/nonesuch'
      mv: path too big (max 4096): /nonesuch/LONG/y
      mv: can't rename directory p/s: permission denied
      mv: can't create p/h: permission denied: 'p/h'
      mv: can't remove p/f: permission denied
      mv: can't remove p/g: permission denied
      mv status
      mv: can't open d/f: permission denied: 'd/f'
      new
      d/m
      n
      c
      c
      """

  @FOG_RC_RUN_261
  Scenario: cleanname takes out empty and . elements and takes back .. as libc's cleanname does
    When rc runs the script
      """
      cleanname a//b/./c/.. /../x ./../y ../../z '' . './#c/x' '#c/..' a/../.. /a/b/../../..
      cleanname -d /usr/glenda x /abs ../up
      cleanname -d
      cleanname
      ~ $status 'cleanname '[0-9]*': usage' && echo usage status
      cleanname 'a/../#c/x' './x/y/../../#c' 'a/../b/../#c' '#c/./x' '#c/x'
      cleanname a && echo ok
      cleanname -x a
      """
    Then it prints
      """
      a/b
      /x
      ../y
      ../../z
      .
      .
      ./#c/x
      .
      ..
      /
      /usr/glenda/x
      /abs
      /usr/up
      usage: cleanname [-d pwd] name...
      usage: cleanname [-d pwd] name...
      usage status
      ./#c/x
      ./#c
      ./#c
      #c/x
      #c/x
      a
      ok
      usage: cleanname [-d pwd] name...
      """

  @FOG_RC_RUN_262
  Scenario: basename gives a name's last element without the suffix given, or with -d the rest
    When rc runs the script
      """
      basename /a/b/c.c
      basename /a/b/c.c .c
      basename c.c c.c
      basename x .c
      basename a/
      basename -d /a/b/c
      basename -d c
      basename -d /c
      basename -d a b
      basename
      ~ $status 'basename '[0-9]*': usage' && echo usage status
      basename a b c
      basename /a/b && echo ok
      """
    Then it prints
      """
      c.c
      c

      x

      /a/b
      .

      .
      usage: basename [-d] string [suffix]
      usage status
      usage: basename [-d] string [suffix]
      b
      ok
      """

  @FOG_RC_RUN_263
  Scenario: tee copies its input to each file and to its output, adding to them with -a
    When rc runs the script
      """
      mkdir /tmp/tee; cd /tmp/tee
      echo one | tee a b
      cat a b
      echo two | tee -a a
      cat a
      echo three | tee -a e
      cat e
      echo four | tee /nonesuch/x c
      cat c
      echo five | tee -iu d
      cat d
      tee -z
      ~ $status 'tee '[0-9]*': usage' && echo usage status
      """
    Then it prints
      """
      one
      one
      one
      two
      one
      two
      three
      three
      tee: cannot open /nonesuch/x: file does not exist: '/nonesuch'
      four
      four
      five
      five
      usage: tee [-ai] [file ...]
      usage status
      """

  @FOG_RC_RUN_264
  Scenario: tee -i ends without error when an interrupt cuts its read short, which kills a tee without it
    When rc runs the script
      """
      for(flag in -i -a){
          {sleep 2} | @{cat /dev/ppid >/tmp/tp; exec tee $flag /tmp/ti} >/dev/null &
          t=$apid
          sleep 1
          echo -n interrupt >/proc/`{cat /tmp/tp}^/note
          wait $t
          if(~ $status *interrupt) echo $flag: killed
          if not echo $flag: ended
      }
      """
    Then it prints
      """
      -i: ended
      -a: killed
      """

  @FOG_RC_RUN_265
  Scenario: cmp says where two files first differ, or which ends first, from the offsets given
    When rc runs the script
      """
      mkdir /tmp/cmp; cd /tmp/cmp
      echo 'abc
      def' >a
      echo 'abc
      dxf' >b
      echo abc >c
      cmp a a && echo same
      cmp a b
      ~ $status 'cmp '[0-9]*': differ' && echo differ status
      cmp -L a b
      cmp -l a b
      cmp -s a b || echo silent
      cmp a c
      ~ $status 'cmp '[0-9]*': EOF' && echo EOF status
      cmp c a
      cmp -s a c || echo silent
      cmp a b 4 4
      cmp a b 6 6 && echo same from 6
      cmp a b 0x6
      cmp a b x
      ~ $status 'cmp '[0-9]*': usage' && echo usage status
      cmp a /nonesuch
      ~ $status 'cmp '[0-9]*': open' && echo open status
      cmp -s /nonesuch a
      cmp a
      cmp -z a b
      echo -n ab >s1; echo -n axc >s2
      cmp -l s1 s2
      echo a | cmp /fd/0 s1 5
      ~ $status *'cmp '[0-9]*': seek' && echo seek status
      echo a | cmp -s /fd/0 s1 5
      ~ $status *'cmp '[0-9]*': seek' && echo seek status
      seq 1 20000 >big1; sed 's/^19999$/x/' big1 >big2
      cmp big1 big2
      cmp -L big1 big2
      cmp -l big1 big2
      cmp big1 big1 70000 70000 && echo same past 64K
      """
    Then it prints
      """
      same
      a b differ: char 6
      differ status
      a b differ: char 6 line 2
           6 0x65 0x78
      silent
      EOF on c after 4 bytes
      EOF status
      EOF on c after 4 bytes
      silent
      a b differ: char 2
      same from 6
      a b differ: char 1
      usage: cmp [-lLs] file1 file2 [offset1 [offset2] ]
      usage status
      /nonesuch: file does not exist: '/nonesuch'
      open status
      usage: cmp [-lLs] file1 file2 [offset1 [offset2] ]
      usage: cmp [-lLs] file1 file2 [offset1 [offset2] ]
           2 0x62 0x78
      EOF on s1 after 2 bytes
      cmp: /fd/0: seek by 5: seek on a stream
      seek status
      seek status
      big1 big2 differ: char 108883
      big1 big2 differ: char 108883 line 19999
      108883 0x31 0x78
      108884 0x39 0x0a
      108885 0x39 0x32
      108886 0x39 0x30
      108887 0x39 0x30
      108888 0x0a 0x30
      108889 0x32 0x30
      108890 0x30 0x0a
      EOF on big2 after 108890 bytes
      same past 64K
      """

  @FOG_RC_RUN_266
  Scenario: uniq gives each run of equal lines once, counted, or only the repeated or the single ones, past more fields than a line has
    When rc runs the script
      """
      rm -rf /tmp/uq; mkdir /tmp/uq; cd /tmp/uq
      echo 'a
      a
      b
      c c
      c d
      c d
      e' >f
      echo -n z >>f
      echo 'ab
      abc
      abd' >g
      uniq f
      uniq -c f
      uniq -u f
      uniq -d f
      uniq -1 f
      uniq +1 <f
      uniq g
      uniq -s g
      uniq /nonesuch
      ~ $status 'uniq '[0-9]*': cannot open /nonesuch' && echo cannot open status
      uniq f g
      a=aaaaaaaaaaaaaaaa
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      {echo $a$a$a; echo b; echo b} >l
      uniq l | wc -c
      {echo $a$a$a$a$a$a$a$a; echo b} >l
      uniq l | wc -c
      echo 'a
      a
      b' >h
      uniq - h
      uniq h && echo ok
      echo ' x a
        y a
      z	 a
      w b
      v  b' >k
      uniq -1 k
      uniq -c -1 k
      uniq -2 k
      uniq +2 k
      uniq -3 k
      """
    Then it prints
      """
      a
      b
      c c
      c d
      e
         2 a
         1 b
         1 c c
         2 c d
         1 e
      b
      c c
      e
      a
      c d
      a
      c c
      c d
      e
      a
      c c
      c d
      e
      ab
      abc
      abd
      ab
      uniq: cannot open /nonesuch
      cannot open status
      uniq: unexpected argument g
        12291
            0
      a
      b
      a
      b
      ok
       x a
      z	 a
      w b
      v  b
         2  x a
         1 z	 a
         1 w b
         1 v  b
       x a
       x a
        y a
      z	 a
      w b
      v  b
       x a
      """

  @FOG_RC_RUN_267
  Scenario: tr translates, deletes and squeezes runes, its strings taking ranges and escapes
    When rc runs the script
      """
      echo hello | tr a-y b-z
      echo hello | tr -d l
      echo aabbccdd | tr -s abc abc
      echo hello world | tr -c a-z _; echo
      echo hello, world | tr -cs a-z '\n'; echo
      echo aabbcab | tr -ds a b
      echo hello world | tr -dc 'lo\n'; echo
      echo abcxn | tr abcxn '\x41\102\nx\xg'
      echo abc | tr 'a\x' 'xy'
      echo abc | tr a-c '\x3b1-\x3b3'
      echo héllo αβγ | tr é-ε e-i
      echo hello | tr x-x ol
      echo hello | tr l-l-o L
      echo ÿ | tr '\377' y
      echo abc | tr -c b '-'; echo
      echo abcdef | tr -c a-c xy; echo
      echo abcdef | tr -cs a xy; echo
      echo abcdef | tr -c a; echo
      echo abc | tr ab x
      tr aa xy
      ~ $status 'tr '[0-9]*': ambiguous translation' && echo ambiguous status
      tr z-a x
      ~ $status 'tr '[0-9]*': invalid range specification' && echo range status
      tr '\777' x
      tr '\400' x </dev/null
      ~ $status 'tr '[0-9]*': character > 0377' && echo character status
      tr
      tr -d
      tr -ds a
      tr a b c
      tr -x a b
      ~ $status 'tr '[0-9]*': usage' && echo usage status
      tr a b <[0=]
      ~ $status 'tr '[0-9]*': read error: fd out of range or not open' && echo read status
      echo a | tr a b >[1=]
      ~ $status 'tr '[0-9]*': write error: fd out of range or not open' && echo write status
      a=aaaaaaaaaaaaaaaa
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a^$a^a
      echo -n $a$a$a$a$a$a$a$a$a$a$a$a$a$a$a^é^$a >/tmp/tr4096
      tr aé bE </tmp/tr4096 >/tmp/tr4096o
      cat /tmp/tr4096o | tr -d b; echo
      cat /tmp/tr4096o | tr -cd b | wc -c
      echo a | tr a b && echo ok
      echo aab | tr -d aa
      echo abc | tr b '\0' | tr -d '\0'
      echo abc | tr b '\0' | tr -dc '\0' | xd -c
      echo abbc | tr b '\0' | tr -ds x '\0' | xd -c
      echo abc | tr b '\0' | tr -c '\0a' x | xd -c
      echo abc | tr b '\0' | tr '\0' x
      echo ab | tr ab 'y\0' | xd -c
      echo axxb | tr x '\0' | tr -s a 'b\0' | xd -c
      echo abc | tr -c a 'y\0' | xd -c
      echo abcd | tr a-d '\0-\003' | tr '\0-\003' w
      echo a- | tr 'a-' xy
      echo '`a' | tr a-c x-z
      echo -- -x | tr -- '-x' ab
      echo a | tr a '\001' | tr -d x | xd -c
      echo 􏿾 | tr -ds x 􏿾
      echo 􏿾􏿾 | tr -s 􏿾 􏿾
      echo 􏿿 | tr 􏿿 x
      a=aaaaaaaaaaaaaaaa
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      echo -n $a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a | tr a € | wc -c
      b=$a^aaaaaaaaaaaaaaa
      c=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$b
      echo -n $c^é^$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a >/tmp/trbig
      tr aé bE </tmp/trbig | tr -d b; echo
      tr aé bE </tmp/trbig | tr -cd b | wc -c
      """
    Then it prints
      """
      ifmmp
      heo
      abcdd
      hello_world_
      hellonworldn
      bcb
      llool
      ABnxx
      xbc
      αβγ
      hello iii
      helll
      heLLL
      y
      -b--
      abcyyyy
      ay
      usage: tr [-cds] [string1 [string2]]

      xxc
      tr: ambiguous translation
      ambiguous status
      tr: invalid range specification
      range status
      tr: character > 0377
      tr: character > 0377
      character status
      usage: tr [-cds] [string1 [string2]]
      usage: tr [-cds] [string1 [string2]]
      usage: tr [-cds] [string1 [string2]]
      usage: tr [-cds] [string1 [string2]]
      usage: tr [-cds] [string1 [string2]]
      usage status
      tr: read error: fd out of range or not open
      read status
      tr: write error: fd out of range or not open
      write status
      E
         4368
      b
      ok
      b
      ac
      0000000  00
      0000001 
      0000000   a 00  c \n
      0000004 
      0000000   a 00  x  x
      0000004 
      axc
      0000000   y 00 \n
      0000003 
      0000000   b 00  b \n
      0000004 
      0000000   a 00 00 00
      0000004 
      wwww
      xy
      `x
      aa ab
      0000000  01 \n
      0000002 
      􏿾
      􏿾
      x
        12288
      E
        12303
      """

  @FOG_RC_RUN_268
  Scenario: tail prints the end of a file or of its input, from a count of lines or bytes, backwards, or as it grows
    When rc runs the script
      """
      mkdir /tmp/tl; cd /tmp/tl
      for(i in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15) echo $i >>f
      tail f | tr '\x0a' ' '; echo
      tail -3 f | tr '\x0a' ' '; echo
      tail +13 f | tr '\x0a' ' '; echo
      tail -n 2 f | tr '\x0a' ' '; echo
      tail -n +14 f | tr '\x0a' ' '; echo
      tail -c 5 f | tr '\x0a' ' '; echo
      tail +30c f | tr '\x0a' ' '; echo
      tail -c+30 f | tr '\x0a' ' '; echo
      tail -r -3 f | tr '\x0a' ' '; echo
      tail -3r f | tr '\x0a' ' '; echo
      tail -r f | tr '\x0a' ' '; echo
      tail -0 f | tr '\x0a' ' '; echo
      cat f | tail -3 | tr '\x0a' ' '; echo
      cat f | tail -3r | tr '\x0a' ' '; echo
      cat f | tail -r | tr '\x0a' ' '; echo
      cat f | tail -c 4 | tr '\x0a' ' '; echo
      cat f | tail +14 | tr '\x0a' ' '; echo
      cat f | tail +30c | tr '\x0a' ' '; echo
      cat f | tail -0 | tr '\x0a' ' '; echo
      cat f | tail +0 | tr '\x0a' ' '; echo
      echo -n abc | tail -1; echo
      echo -n 'a
      b' | tail -1r
      {echo; echo a; echo b} >g
      tail -2 g | tr '\x0a' ' '; echo
      tail -2r g | tr '\x0a' ' '; echo
      touch e; tail e; tail -f e &
      sleep 1; echo kill >/proc/$apid/note
      tail +100c f; tail +100 f; cat f | tail +100
      tail -c 100 f
      ~ $status '' && echo empty status
      tail -5 -5 f
      tail -r -c 3 f
      tail +3r f
      ~ $status 'tail '[0-9]*': incompatible options' && echo incompatible status
      tail -3000000b f
      ~ $status 'tail '[0-9]*': too big' && echo too big status
      tail -2x f; tail -n; tail -n x f; tail f f
      ~ $status 'tail '[0-9]*': usage' && echo usage status
      tail /nonesuch
      ~ $status 'tail '[0-9]*': /nonesuch' && echo nonesuch status
      cd /; tail -- /nonesuch; tail -x; tail +x; cd /tmp/tl
      echo a | tail -f
      a=aaaaaaaaaaaaaaaa
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      echo -n $a$a$a$a$a$a$a$a$a >big
      cat big | tail -c 36000 | wc -c
      tail -c 36000 big | wc -c
      cat big | tail -c 36000 >[1=]
      tail -c 36000 big >[1=]
      ~ $status '' && echo empty status
      tail - f | tr '\x0a' ' '; echo
      tail -c3 -5c f | tr '\x0a' ' '; echo
      tail +0 f | tr '\x0a' ' '; echo
      tail -0b f | tr '\x0a' ' '; echo
      echo abc | tail +10c; echo end10c
      {echo 'a
      b
      c'; sleep 1; echo -n q} | tail +5; echo endstale
      seq 1 30000 | tail -2
      seq 1 30000 | tail -c 7
      seq 1 30000 | tail -r | sed 2q
      echo -n 'a
      b
      c' | tail -1; echo
      echo -n abc | tail -r
      cat /dev/null | tail -r; echo endempty
      seq 1 5 | tail -2r
      seq 1 30000 | tail -30000 | sed 1q
      seq 1 30000 | tail -c 40000 | sed 1q
      echo end
      """
    Then it prints
      """
      6 7 8 9 10 11 12 13 14 15 
      13 14 15 
      13 14 15 
      14 15 
      14 15 
      4 15 
      14 15 
      14 15 
      15 14 13 
      15 14 13 
      15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 
      1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 
      13 14 15 
      15 14 13 
      15 14 13 12 11 10 9 8 7 6 5 4 3 2 1 
       15 
      14 15 
      14 15 

      1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 
      abc
      b
       a b 
      b a 
      tail: : negative i/o offset
      empty status
      tail: excess option: 
      tail: incompatible options: 
      tail: incompatible options: 
      incompatible status
      tail: too big: 
      too big status
      usage: tail [-n N] [-c N] [-f] [-r] [+-N[bc][fr]] [file]
      usage: tail [-n N] [-c N] [-f] [-r] [+-N[bc][fr]] [file]
      usage: tail [-n N] [-c N] [-f] [-r] [+-N[bc][fr]] [file]
      usage: tail [-n N] [-c N] [-f] [-r] [+-N[bc][fr]] [file]
      usage status
      tail: /nonesuch: file does not exist: '/nonesuch'
      nonesuch status
      tail: /nonesuch: file does not exist: '/nonesuch'
      tail: -x: file does not exist: '-x'
      tail: +x: file does not exist: '+x'
      a
        36000
        36000
      tail: : fd out of range or not open
      tail: : inappropriate use of fd
      empty status
      usage: tail [-n N] [-c N] [-f] [-r] [+-N[bc][fr]] [file]

      tail: excess option: 

      1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 

      end10c
      endstale
      29999
      30000

      30000
      30000
      29999
      c
      abc
      endempty
      5
      4
      1
      334
      end
      """

  @FOG_RC_RUN_269
  Scenario: tail -f prints what is added to a file every five seconds, from the start again of one that shrank
    When rc runs the script, which sleeps for 11 seconds
      """
      cd /tmp
      echo a >h; echo b >>h
      tail -f h >o &
      t=$apid
      tail +1f h >p &
      u=$apid
      sleep 1; echo c >>h; sleep 5; echo d >h; sleep 5
      echo kill >/proc/$t/note; echo kill >/proc/$u/note
      cat o
      cmp o p && echo the same
      """
    Then it prints
      """
      a
      b
      c
      d
      the same
      """

  @FOG_RC_RUN_270
  Scenario: xd dumps its input in each format given, each address as the -a before it says, and its write errors are fatal
    When rc runs the script
      """
      mkdir /tmp/xt; cd /tmp/xt
      for(i in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15) echo $i >>f
      echo -n 'héllo xwörld
      yÿ' | tr xy '\x09\x09' >u
      echo -n 'aaaaé€bbbcccdd' >v
      xd f
      xd -c f
      xd -c u
      xd -b f
      xd -1o u
      xd -2d u
      xd -wx u
      xd -4o u
      xd -ld u
      xd -8x v
      xd -vd v
      xd -vo v
      xd -s -2x u
      xd -s -4x u
      xd -s -8x v
      xd -s -vd v
      xd -c -x f
      xd -x -ao -c -ad -1d f
      xd -ad f
      xd -ao -b f
      a=aaaaaaaaaaaaaaaa
      echo -n $a^$a^$a^bbbbbbbbbbbbbbbb^$a^$a >rep
      xd -r -c rep
      xd -c rep
      xd </dev/null
      xd f u
      xd f /nonesuch
      ~ $status 'xd '[0-9]*': error' && echo error status
      xd -u f /nonesuch
      xd -c -
      xd <[0=]
      ~ $status 'xd '[0-9]*': read error: fd out of range or not open' && echo read status
      cat f | xd >[1=]
      ~ $status 'xd '[0-9]*': write error: fd out of range or not open' && echo write status
      xd f >[1=]
      xd -q; xd -rx; xd -a; xd -ay; xd -aox; xd -xc; xd -cx; xd -- f; xd -é
      ~ $status 'xd '[0-9]*': usage' && echo usage status
      xd -x -x -x -x -x -x -x -x -x </dev/null
      xd -x -x -x -x -x -x -x -x -x -x </dev/null
      xd -sx; xd -ux
      xd f >/dev/null && echo xd ok
      xd /nonesuch /nonesuch2
      ~ $status 'xd '[0-9]*': error' && echo two errors status
      echo -n 'rbd' | tr rbd '\015\010\177' >ctl; xd -c ctl
      echo -n 0000000000000000x | tr 0 '\000' >nul16; xd nul16
      xd -r nul16; echo -n 00000000000000000000000000000000 | tr 0 '\000' | xd -r
      xd f u >/dev/null && echo two files ok
      xd -x -x -x -x -x -x -x -x -x -x </dev/null; ~ $status 'xd '[0-9]*': usage' && echo formats status
      echo end
      """
    Then it prints
      """
      0000000  310a320a 330a340a 350a360a 370a380a
      0000010  390a3130 0a31310a 31320a31 330a3134
      0000020  0a31350a
      0000024 
      0000000   1 \n  2 \n  3 \n  4 \n  5 \n  6 \n  7 \n  8 \n
      0000010   9 \n  1  0 \n  1  1 \n  1  2 \n  1  3 \n  1  4
      0000020  \n  1  5 \n
      0000024 
      0000000   h c3 a9  l  l  o    \t  w c3 b6  r  l  d \n \t
      0000010  c3 bf
      0000012 
      0000000  31 0a 32 0a 33 0a 34 0a 35 0a 36 0a 37 0a 38 0a
      0000010  39 0a 31 30 0a 31 31 0a 31 32 0a 31 33 0a 31 34
      0000020  0a 31 35 0a
      0000024 
      0000000  150 303 251 154 154 157 040 011 167 303 266 162 154 144 012 011
      0000010  303 277
      0000012 
      0000000  26819 43372 27759 08201 30659 46706 27748 02569
      0000010  50111
      0000012 
      0000000  68c3 a96c 6c6f 2009 77c3 b672 6c64 0a09
      0000010  c3bf
      0000012 
      0000000  15060724554 15433620011 16760733162 15431005011
      0000010  30357600000
      0000012 
      0000000  1757653356 1819222025 2009314930 1818495497
      0000010  3284074496
      0000012 
      0000000  61616161c3a9e282 ac62626263636364
      0000010  6400000000000000
      0000011 
      0000000  07016996766942356098 12421598896955024228
      0000010  07205759403792793600
      0000011 
      0000000  0605413026070352361202 1261423046114330661544
      0000010  0620000000000000000000
      0000011 
      0000000  c368 6ca9 6f6c 0920 c377 72b6 646c 090a
      0000010  bfc3
      0000012 
      0000000  6ca9c368 09206f6c 72b6c377 090a646c
      0000010  0000bfc3
      0000012 
      0000000  82e2a9c361616161 64636363626262ac
      0000010  0000000000000064
      0000011 
      0000000  09431287226284728673 07233734704990675628
      0000010  00000000000000000100
      0000011 
      0000000   1 \n  2 \n  3 \n  4 \n  5 \n  6 \n  7 \n  8 \n
            0  310a320a 330a340a 350a360a 370a380a
      0000010   9 \n  1  0 \n  1  1 \n  1  2 \n  1  3 \n  1  4
           10  390a3130 0a31310a 31320a31 330a3134
      0000020  \n  1  5 \n
           20  0a31350a
      0000024 
      0000000  310a320a 330a340a 350a360a 370a380a
            0   1 \n  2 \n  3 \n  4 \n  5 \n  6 \n  7 \n  8 \n
            0  049 010 050 010 051 010 052 010 053 010 054 010 055 010 056 010
      0000010  390a3130 0a31310a 31320a31 330a3134
           20   9 \n  1  0 \n  1  1 \n  1  2 \n  1  3 \n  1  4
           16  057 010 049 048 010 049 049 010 049 050 010 049 051 010 049 052
      0000020  0a31350a
           40  \n  1  5 \n
           32  010 049 053 010
      0000036 
      0000000  310a320a 330a340a 350a360a 370a380a
      0000016  390a3130 0a31310a 31320a31 330a3134
      0000032  0a31350a
      0000036 
      0000000  31 0a 32 0a 33 0a 34 0a 35 0a 36 0a 37 0a 38 0a
      0000020  39 0a 31 30 0a 31 31 0a 31 32 0a 31 33 0a 31 34
      0000040  0a 31 35 0a
      0000044 
      0000000   a  a  a  a  a  a  a  a  a  a  a  a  a  a  a  a
      *
      0000030   b  b  b  b  b  b  b  b  b  b  b  b  b  b  b  b
      0000040   a  a  a  a  a  a  a  a  a  a  a  a  a  a  a  a
      *
      0000060 
      0000060 
      0000000   a  a  a  a  a  a  a  a  a  a  a  a  a  a  a  a
      0000010   a  a  a  a  a  a  a  a  a  a  a  a  a  a  a  a
      0000020   a  a  a  a  a  a  a  a  a  a  a  a  a  a  a  a
      0000030   b  b  b  b  b  b  b  b  b  b  b  b  b  b  b  b
      0000040   a  a  a  a  a  a  a  a  a  a  a  a  a  a  a  a
      0000050   a  a  a  a  a  a  a  a  a  a  a  a  a  a  a  a
      0000060 
      0000060 
      0000000 
      0000000 
      f
      0000000  310a320a 330a340a 350a360a 370a380a
      0000010  390a3130 0a31310a 31320a31 330a3134
      0000020  0a31350a
      0000024 
      u
      0000000  68c3a96c 6c6f2009 77c3b672 6c640a09
      0000010  c3bf0000
      0000012 
      xd: can't open /nonesuch
      f
      0000000  310a320a 330a340a 350a360a 370a380a
      0000010  390a3130 0a31310a 31320a31 330a3134
      0000020  0a31350a
      0000024 
      error status
      f
      0000000  310a320a 330a340a 350a360a 370a380a
      0000010  390a3130 0a31310a 31320a31 330a3134
      xd: can't open /nonesuch
      0000020  0a31350a
      0000024 
      xd: can't open -
      read error: fd out of range or not open
      read status
      write error: fd out of range or not open
      write status
      write error: fd out of range or not open
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage status
      0000000 
            0 
            0 
            0 
            0 
            0 
            0 
            0 
            0 
      0000000 
      xd: too many formats (max 10)
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      usage: xd [-u] [-r] [-s] [-a{odx}] [-c|{b1w2l4v8}{odx}] ... file ...
      xd ok
      xd: can't open /nonesuch
      xd: can't open /nonesuch2
      two errors status
      0000000  \r \b 7f
      0000003 
      0000000  00000000 00000000 00000000 00000000
      0000010  78000000
      0000011 
      0000000  00000000 00000000 00000000 00000000
      0000010  78000000
      0000011 
      0000000  00000000 00000000 00000000 00000000
      *
      0000020 
      0000020 
      two files ok
      xd: too many formats (max 10)
      formats status
      end
      """

  @FOG_RC_RUN_271
  Scenario: du totals each directory in blocks, units, bytes or qids, counting a directory it has seen once
    When rc runs the script
      """
      mkdir /tmp/du; cd /tmp/du
      a=aaaaaaaaaaaaaaaa
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      mkdir d d/e 'x y'
      echo -n hello >a
      echo -n $a$a$a$a$a$a$a$a$a$a$a$a >d/e/b
      touch 'x y/w'
      cd d
      du
      du -a
      du -s
      du -n
      du -b 1
      du -b 2k
      du -b k
      du -b kk
      du -b 3x
      du -e
      du -h
      du -h -n
      du -p k
      du -p m
      du -p ''
      du -p Y
      du -p E
      cd ..
      du -p x; ~ $status 'du '[0-9]*': unknown suffix x' && echo suffix status x
      du -e a; du -e -p m a; du -e -b 1 a
      du -h -b 1023 a; du -h -b 1024 a; du -h -b 1048576 a; du -h -b 1073741824 a
      du -h -b 1099511627776 a; du -h -b 1125899906842624 a; du -h -b 1152921504606846976 a
      du -h -p k -b 2000 a
      du -p g a; du -p t a; du -p p a; du -p z a
      ~ $status 'du '[0-9]*': unknown suffix x' && echo suffix status
      du 'x y'
      du -a 'x y'
      du -ah -b 1 d
      du -ae -b 1 d
      du a d/e/b
      du /nonesuch
      ~ $status '' && echo nonesuch status
      du -f /nonesuch
      x=`{du -q a}
      y=`{ls -q a}
      ~ $y(1) '('^$x(1) && ~ $x(2) a && echo qid of a
      x=`{du -qs d}
      y=`{ls -qd d}
      ~ $y(1) '('^$x(1) && echo qid of d
      du -x
      ~ $status 'du '[0-9]*': usage' && echo usage status
      du -r d
      chmod 0 d/e/b
      du -r d
      du -ar d
      chmod 0 d/e
      du d
      chmod 755 d/e; chmod 644 d/e/b
      mkdir /tmp/dl /tmp/dl/l
      bind /tmp/dl /tmp/dl/l
      du /tmp/dl
      unmount /tmp/dl/l
      """
    Then it prints
      """
      3	./e
      3	.
      3	./e/b
      3	./e
      3	.
      3	.
      3072	./e/b
      3072	./e
      3072	.
      3	./e
      3	.
      4	./e
      4	.
      3	./e
      3	.
      1024	./e
      1024	.
      3	./e
      3	.
      3	./e
      3	.
      3k	./e
      3k	.
      3k	./e/b
      3k	./e
      3k	.
      3	./e
      3	.
      1	./e
      1	.
      3072	./e
      3072	.
      3	./e
      3	.
      1	./e
      1	.
      du: unknown suffix x
      suffix status x
      1	a
      0.000976563	a
      0.00488281	a
      1023	a
      1k	a
      1M	a
      1G	a
      4G	a
      4G	a
      4G	a
      1.95313	a
      1	a
      1	a
      1	a
      1	a
      0	'x y'
      0	'x y/w'
      0	'x y'
      3k	d/e/b
      3k	d/e
      3k	d
      3	d/e/b
      3	d/e
      3	d
      1	a
      3	d/e/b
      du: /nonesuch: file does not exist: '/nonesuch'
      0	/nonesuch
      nonesuch status
      0	/nonesuch
      qid of a
      qid of d
      usage: du [-aefhnqstu] [-b size] [-p si-pfx] [file ...]
      usage status
      du: d/e/b: permission denied: 'd/e/b'
      du: d/e/b: permission denied: 'd/e/b'
      du: d/e: permission denied: 'd/e'
      0	d/e
      0	d
      0	/tmp/dl/l
      0	/tmp/dl
      """

  @FOG_RC_RUN_272
  Scenario: du -t gives each file's and directory's modified time, and -tu its accessed time
    Given the clock reads 1000000000
    And "/tmp/t" holds "x"
    And the clock moves on by 100 seconds
    When rc runs the script
      """
      cat /tmp/t >/dev/null
      du -t /tmp/t
      du -tu /tmp/t
      du -u /tmp/t
      mkdir /tmp/td; echo >/tmp/td/f
      du -t /tmp/td
      du -at /tmp/td
      """
    Then it prints
      """
      1000000000	/tmp/t
      1000000100	/tmp/t
      1024	/tmp/t
      1000000100	/tmp/td
      1000000100	/tmp/td/f
      1000000100	/tmp/td
      """

  @FOG_RC_RUN_273
  Scenario: seq counts from first by incr to last, each value as its format reads the double
    When rc runs the script
      """
      seq 3
      seq 2 4
      seq 1 2 7
      seq 5 1
      seq 5 -2 1
      seq -5 -3
      seq 0.1 0.1 0.5
      seq -w 8 11
      seq -w 0.5 0.5 2
      seq -w -1 1
      seq -w -10 5 0
      seq -w 1e6 1e6 3e6
      seq -f '%05.1f' 1 3
      seq -f 'x%gy' 2
      seq -f '%d' 3 4
      seq -f '%lld' 1
      seq -f '%x' 2.5
      seq -f '%q' 1
      seq -f '%e' 1
      seq -f '%5.2f|' 1 3
      seq -wf '%3g' 9 11
      seq -f '%3g' -w 9 11
      seq -f '[%g]
      ' 1 2
      seq 1 0 5
      ~ $status 'seq '[0-9]*': zero increment' && echo zero status
      seq
      seq 1 2 3 4
      seq -f
      ~ $status 'seq '[0-9]*': usage' && echo usage status
      seq abc
      seq -0
      seq -2
      seq -w5
      seq 2 0.5 3
      seq 1 0.1 1.3
      seq -w 1 0.1 1.3
      seq 3.5
      seq 1 .3333 2
      seq -- 2
      seq 1e2 1e2 3e2
      seq -f '%.3s|' 0 0
      seq -w 9 10
      seq -w 0.5 5 10.5
      seq 1 1 >/dev/null && echo seq ok
      """
    Then it prints
      """
      1
      2
      3
      2
      3
      4
      1
      3
      5
      7
      5
      3
      1
      -5
      -4
      -3
      0.1
      0.2
      0.3
      0.4
      0.5
      08
      09
      10
      11
      0.5
      1.0
      1.5
      2.0
      -1
      00
      01
      -10
      0-5
      000
      1e+06
      2e+06
      3e+06
        1.0
        2.0
        3.0
      x1y
      x2y
      0
      0
      4607182418800017408
      0
      0
      %q%
      1.000000e+00
       1.00|
       2.00|
       3.00|
      009
      010
      011
      009
      010
      011
      [1]
      [2]
      seq: zero increment
      zero status
      usage: seq [-fformat] [-w] [first [incr]] last
      usage: seq [-fformat] [-w] [first [incr]] last
      usage: seq [-fformat] [-w] [first [incr]] last
      usage status
      2
      2.5
      3
      1
      1.1
      1.2
      1.0
      1.1
      1.2
      1
      2
      3
      1
      1.3333
      1.6666
      1.9999
      1
      2
      100
      200
      300
      <ni|
      09
      10
      00.5
      05.5
      10.5
      seq ok
      """

  @FOG_RC_RUN_274
  Scenario: sed edits its input by addresses, substitutions, the hold space, branches and the texts it adds
    When rc runs the script
      """
      rm -rf /tmp/sd; mkdir /tmp/sd; cd /tmp/sd
      for(i in one two three four five six) echo $i >>f
      sed -n 2p f
      sed 2d f
      sed -n '$p' f
      sed -n '2,4p' f
      sed -n '/two/,/four/p' f
      sed -n '/t/p' f
      sed '2,5!d' f
      sed -n '3,$p' f
      sed -n '4,2p' f
      sed 's/o/0/' f
      sed 's/o/0/g' f
      sed -n 's/e/E/gp' f
      sed 's/\(t\)\(w\)/\2\1/' f
      sed 's/[aeiou]/(&)/g' f
      sed 's/.*/[&]/' f
      sed 's/o/\n/' f
      sed 's/x*/-/g' f
      sed 's/^/> /' f
      sed 's/$/ </' f
      sed -e 's/one/1/' -e 's/two/2/' f
      sed '/one/{
      s/one/ONE/
      p
      }' f
      sed -n '/e$/{s/e$/E/;p;}' f
      sed 'y/otf/OTF/' f
      sed 'y/o\ne/0\n3/' f
      sed '1h;2,$H;$!d;g' f
      sed -n '1h;1!G;$p;h' f
      sed -n 'x;p' f
      sed 'N;s/\n/+/' f
      sed '$!N;P;D' f
      sed -n '$=' f
      sed = f
      sed 3q f
      sed -n '/three/{=;q;}' f
      sed '2i\
      inserted' f
      sed '2a\
      appended\
      twice' f
      sed '2,3c\
      changed' f
      sed '$c\
      last' f
      sed 'c\
      all' f
      echo red >r1
      sed '1r r1' f
      sed '1r nonesuch' f
      sed -n '/o/w out' f; cat out
      sed -n 's/e/E/w out2' f; cat out2
      sed ':a
      s/o/0/
      ta' f
      sed -n '/one/b skip
      p
      : skip' f
      sed 'b end
      s/o/0/
      :end' f
      sed -g 's/e/3/' f
      echo 'tabxend  ' | tr x '\x09' | sed -n l
      echo 'é\back' | sed -n l
      sed -n '/two/,+1p' f
      sed '/x/,/y/d' f
      sed -n '//p' f
      sed -n '/o/s//0/p' f
      echo '#!/bin/rc' | sed 's/#/%/'
      echo 'a.b.c' | sed 's/\./:/g'
      echo 'hello' | sed 's/l\{2\}/L/'
      echo 'aaa' | sed 's/a*/b/g'
      echo 'abc' | sed 's/b*/X/g'
      echo 's/one/uno/
      s/two/dos/' >prog
      sed -f prog f
      echo 'p' >prog2
      sed -n -f prog2 -e '$=' f
      sed
      sed -x f
      sed -e
      sed 'k' f
      sed 's/a/b' f
      sed 's/a/b/x' f
      sed 'y/ab/c/' f
      sed '0p' f
      sed '1,2=' f
      sed '1,2q' f
      sed 'b nolabel' f
      sed ':toolonglabel' f
      sed ':a
      :a' f
      sed '}' f
      sed '{p' f
      sed 's/\(a/b/' f
      sed 's/a/\1/' f
      sed 's/[b-a]/x/' f
      sed 'p ' f
      sed nonesuch1 nonesuch2
      sed p /nonesuch
      """
    Then it prints
      """
      two
      one
      three
      four
      five
      six
      six
      two
      three
      four
      two
      three
      four
      two
      three
      two
      three
      four
      five
      three
      four
      five
      six
      four
      0ne
      tw0
      three
      f0ur
      five
      six
      0ne
      tw0
      three
      f0ur
      five
      six
      onE
      thrEE
      fivE
      one
      two
      three
      four
      five
      six
      (o)n(e)
      tw(o)
      thr(e)(e)
      f(o)(u)r
      f(i)v(e)
      s(i)x
      [one]
      [two]
      [three]
      [four]
      [five]
      [six]

      ne
      tw

      three
      f
      ur
      five
      six
      -o-n-e
      -t-w-o
      -t-h-r-e-e
      -f-o-u-r
      -f-i-v-e
      -s-i-
      > one
      > two
      > three
      > four
      > five
      > six
      one <
      two <
      three <
      four <
      five <
      six <
      1
      2
      three
      four
      five
      six
      ONE
      ONE
      two
      three
      four
      five
      six
      onE
      threE
      fivE
      One
      TwO
      Three
      FOur
      Five
      six
      0n3
      tw0
      thr33
      f0ur
      fiv3
      six
      one
      two
      three
      four
      five
      six
      six
      five
      four
      three
      two
      one

      one
      two
      three
      four
      five
      one+two
      three+four
      five+six
      one
      two
      three
      four
      five
      six
      6
      one
      two
      three
      3
      one
      inserted
      two
      three
      four
      five
      six
      one
      two
      appended
      twice
      three
      four
      five
      six
      one
      changed
      four
      five
      six
      one
      two
      three
      four
      five
      one
      red
      two
      three
      four
      five
      six
      one
      two
      three
      four
      five
      six
      one
      two
      four
      onE
      thrEe
      fivE
      0ne
      tw0
      three
      f0ur
      five
      six
      two
      three
      four
      five
      six
      one
      two
      three
      four
      five
      six
      on3
      two
      thr33
      four
      fiv3
      six
      tab\tend  \n
      \x00e9\\back
      sed: Unrecognized command: /two/,+1p
      one
      two
      three
      four
      five
      sed: First RE may not be null
      0ne
      tw0
      f0ur
      %!/bin/rc
      a:b:c
      hello
      b
      XaXXc
      uno
      dos
      three
      four
      five
      six
      one
      two
      three
      four
      five
      six
      6
      sed: Unknown flag: x
      sed: missing pattern
      sed: Unrecognized command: k
      sed: s command garbled: s/a/b
      sed: x command garbled: s/a/b/x
      sed: y command garbled: y/ab/c/
      sed: line number 0 is illegal
      sed: Only one address allowed: 1,2=
      sed: Only one address allowed: 1,2q
      sed: Undefined label: nolabel
      sed: Label too long: :toolonglabel
      sed: Duplicate labels: :a
      sed: Too many }'s
      sed: Too many {'s
      one
      two
      three
      four
      five
      six
      one
      two
      three
      four
      five
      six
      one
      two
      three
      four
      five
      six
      sed:   command garbled: p 
      sed: onesuch1 command garbled: nonesuch1
      sed: Can't open /nonesuch
      """

  @FOG_RC_RUN_275
  Scenario: grep shows the lines its expression matches, or does not, counted, numbered or named by file
    When rc runs the script
      """
      rm -rf /tmp/gp; mkdir /tmp/gp; cd /tmp/gp
      for(i in apple banana cherry date elderberry fig grape) echo $i >>f
      echo 'Apple pie' >>f
      echo 'kiwi
      date' >g
      grep an f
      grep -v a f
      grep -c a f
      grep -n e f
      grep -i apple f
      grep -i APPLE f
      grep '^b' f
      grep 'y$' f
      grep 'a.a' f
      grep 'r+y' f
      grep 'ap?p' f
      grep 'b(an)+a' f
      grep 'fig|kiwi' f g
      grep '[bc]h?e' f
      grep '[^a-e]ig' f
      grep '[a-cx-z]$' f
      grep 'x*' g
      grep -l a f g
      grep -L kiwi f g
      grep -h kiwi f g
      grep -c e f g
      grep -s fig f
      echo s $status
      grep -s zzz f
      ~ $status 'grep '[0-9]*': no matches' && echo s nomatch
      grep -e fig -e kiwi f g
      echo 'grape
      date' >pf
      grep -f pf f g
      grep -n -e '^d' f g
      grep '*a.p' f
      echo 'a.p' >lit
      grep '*a.p' lit
      echo 'héllo wörld' >u
      grep 'h.llo' u
      grep '[é]' u
      grep -c '[^a-z ]' u
      grep 'w[ö]rld' u
      echo -n 'last line' >nonl
      grep last nonl
      grep last nonl f
      grep -v xyz nonl
      grep 'pie
      kiwi' f g
      grep '\.' lit
      grep 'a\|p' lit
      grep zzz f
      ~ $status 'grep '[0-9]*': no matches' && echo nomatch status
      grep
      grep -x a f
      ~ $status 'grep '[0-9]*': usage' && echo usage status
      grep '' f
      grep '(' f
      grep 'a)' f
      grep '[a' f
      grep '|a' f
      grep 'a||b' f
      ~ $status 'grep '[0-9]*': syntax' && echo syntax status
      grep -e a -e '' f
      grep a /nonesuch
      grep -c a /nonesuch f
      grep -f /nonesuch a
      ~ $status 'grep '[0-9]*': open' && echo open status
      echo -n >empty
      grep -f empty f
      a=aaaaaaaaaaaaaaaa
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      echo $a$a$a$a$a$a$a$a$a^Z >long
      grep Z long | wc -c
      grep -c Z long
      """
    Then it prints
      """
      banana
      cherry
      elderberry
      fig
      Apple pie
      4
      1: apple
      3: cherry
      4: date
      5: elderberry
      7: grape
      8: Apple pie
      apple
      Apple pie
      apple
      Apple pie
      banana
      cherry
      elderberry
      banana
      cherry
      elderberry
      apple
      grape
      banana
      f:fig
      g:kiwi
      cherry
      elderberry
      fig
      banana
      cherry
      elderberry
      kiwi
      date
      f
      g
      f
      kiwi
      f:6
      g:1
      s 
      s nomatch
      f:fig
      g:kiwi
      f:date
      f:grape
      g:date
      f:4: date
      g:2: date
      a.p
      héllo wörld
      héllo wörld
      1
      héllo wörld
      last linenonl:last line
      last linef:Apple pie
      g:kiwi
      a.p
      nomatch status
      usage: grep [-bchiLlnsv] [-e pattern] [-f patternfile] [file ...]
      usage: grep [-bchiLlnsv] [-e pattern] [-f patternfile] [file ...]
      usage status
      grep: empty pattern
      grep: (: syntax error
      grep: a): syntax error
      grep: [a: empty pattern
      grep: |a: empty pattern
      grep: a||b: syntax error
      syntax status
      grep: a: empty pattern
      grep: can't open /nonesuch: file does not exist: '/nonesuch'
      grep: can't open /nonesuch: file does not exist: '/nonesuch'
      f:4
      grep: can't open /nonesuch: file does not exist: '/nonesuch'
      open status
      grep: empty:1: empty pattern
        20482
      1
      """

  @FOG_RC_RUN_276
  Scenario: commands say what a failed read says, as each does
    Given a file server holding "notes" with "hello", on descriptor 3, whose reads fail with "no reading"
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      cd /tmp/fs
      wc notes
      echo hi >/tmp/hi
      cmp notes /tmp/hi
      ~ $status 'cmp '[0-9]*': read error' && echo read error status
      cmp -s /tmp/hi notes
      ~ $status 'cmp '[0-9]*': read error' && echo read error status
      cmp /tmp/hi notes
      tail notes
      ~ $status '' && echo empty status
      xd notes
      grep x notes
      ~ $status 'grep '[0-9]*': no matches' && echo no matches status
      sed p notes
      tr a b <notes
      du -r /tmp/fs
      cp notes /tmp/c
      ~ $status 'cp '[0-9]*': errors' && echo errors status
      uniq notes && echo uniq ends
      """
    Then it prints
      """
      notes: no reading
            0       0       0 notes
      error on notes after 0 bytes
      read error status
      read error status
      error on notes after 0 bytes
      tail: : no reading
      empty status
      read error: no reading
      grep: read error on notes: no reading
      no matches status
      sed: read error: no reading
      tr: read error: no reading
      du: /tmp/fs/notes: no reading
      cp: error reading notes: no reading
      errors status
      uniq ends
      """

  @FOG_RC_RUN_277
  Scenario: cp -g and -u set the copy's group, and -u its owner, by a wstat a plain cp does not send
    Given a file server holding "notes" with "hello", on descriptor 3
    When rc runs the script
      """
      mkdir /tmp/fs; mount -c /fd/3 /tmp/fs
      echo x >/tmp/a
      cp /tmp/a /tmp/fs/c1
      cp -g /tmp/a /tmp/fs/c2
      cp -u /tmp/a /tmp/fs/c3
      """
    Then it prints nothing
    And the file server was sent 2 wstats

  @FOG_RC_RUN_279
  Scenario: date lays out the seconds given in GMT or the zone of $timezone, by its format's runs of letters
    When rc runs the script
      """
      date -u 0
      date -u 1000000000
      date -un 1000000000
      date -ut 1000000000
      date -ui 1000000000
      date -u -f 'W WW WWW M MM MMM MMMM D DD o h hh H HH m mm s ss A a' 1700000000
      date -u -f '_D __MM ___hh Y YY YYYY Z ZZ ZZZ z ___Z __ZZ ______ZZZ' 86399
      date -u -f 'ZZZZ|é|Y?h[a\]b[c]d]x' 1000000000
      date -u -f 't tt ttt u uu uuu uuuu n nn nnn nnnn nnnnn nnnnnn __ttt' 5
      date -u -f o 1000000000; date -u -f o 1001000000; date -u -f o 1001100000; date -u -f o 1003000000
      date -u -- -1
      date -u 0x7fffffff
      date -u 077
      date -u -- -62135596800
      date -u -- -62135596801
      date -u -- -100000000000
      date -u 253402300800
      date -u 11000000000000
      date -un -- -62135596801
      echo 'XST -18000 XDT -14400
       1000000000 1100000000' > /env/timezone
      date 999999999; date 1000000000; date 1000018001; date 1100000000; date 1100014401; date -t 1050000000; date -n 1050000000
      echo '  ABCDEFGHIJKLMNOP 3600 Q 0' > /env/timezone; date 0
      echo 'ABCDEFGHIJKLMNOP 3600 QRS -7200 1 3' > /env/timezone; date 0; date 2; date 5
      echo 'ABCDEFGHIJKLMNOPQ 0 ABC 0' > /env/timezone; date 0
      echo 'AB 0 ABC 0' > /env/timezone; date 0
      ~ $status 'date '[0-9]*': timezone: truncated name' && echo timezone status
      echo 'ABC 1x ABC 0' > /env/timezone; date 0
      echo 'ABC -1-2 ABC 0' > /env/timezone; date 0
      echo -n 'ABC 12' > /env/timezone; date 0
      echo -n 'ABC 0 ABC 0 5' > /env/timezone; date 0
      echo 'ABC 0 ABC 0 5 x' > /env/timezone; date 0
      echo 'ABC 0 ABC 9999999999' > /env/timezone; date 0
      {echo ABC 0 ABC 0; seq 1 150} > /env/timezone; date 0
      {echo ABC 0 ABC 0; seq 1 149} > /env/timezone; date 0
      timezone=(XST -18000 XDT -14400); date 0
      rm /env/timezone; date 0
      date -x
      date 1 2
      date -f
      ~ $status 'date '[0-9]*': usage' && echo usage status
      date -u -f YYY 0; date -u -f MMMMM 0; date -u -f DDD 0; date -u -f oo 0; date -u -f WWWW 0; date -u -f HHH 0
      ~ $status 'date '[0-9]*': garbled format HHH' && echo garbled status
      date -u -f tttt 0; date -u -f uuuuu 0; date -u -f nnnnnnn 0; date -u -f AA 0; date -u -f aa 0; date -u -f '[abc' 0; date -u -f hhh 0; date -u -f mmm 0; date -u -f sss 0
      echo -n abc >/tmp/bt; @{rfork n; bind /tmp/bt /dev/bintime; date -un}
      touch /tmp/wo; chmod 200 /tmp/wo; @{rfork n; bind /tmp/wo /dev/bintime; date -un}
      echo end
      """
    Then it prints
      """
      Thu Jan  1 00:00:00 GMT 1970
      Sun Sep  9 01:46:40 GMT 2001
      1000000000
      2001-09-09T01:46:40+00:00
      2001-09-09
      3 Tue Tuesday 11 11 Nov November 14 14 th 22 22 10 10 13 13 20 20 PM pm
       1   01    23 1970 70 1970 +0000 +00:00 GMT +0000 +0000 +00:00       GMT
      |é|20011a]b[c]dx
      0 000 000 0 000 0 000000 0 000   0 000000     0 000000000   000
      th
      th
      st
      th
      Wed Dec 31 23:59:59 GMT 1969
      Tue Jan 19 03:14:07 GMT 2038
      Thu Jan  1 00:01:03 GMT 1970
      Mon Jan  1 00:00:00 GMT    1
      Sun Dec 31 23:59:59 GMT   -1
      Thu Mar 22 14:13:20 GMT -1200
      Sat Jan  1 00:00:00 GMT 10000
      Mon Feb 14 19:33:20 GMT 350546
      -62167132801
      Sat Sep  8 20:46:39 XST 2001
      Sat Sep  8 20:46:40 XST 2001
      Sun Sep  9 02:46:41 XDT 2001
      Tue Nov  9 07:33:20 XDT 2004
      Tue Nov  9 11:33:21 XDT 2004
      2003-04-10T14:40:00-04:00
      1050000000
      date: timezone: truncated name
      Thu Jan  1 01:00:00 ABCDEFGHIJKLMNO 1970
      Thu Jan  1 01:00:02 ABCDEFGHIJKLMNO 1970
      Thu Jan  1 01:00:05 ABCDEFGHIJKLMNO 1970
      date: timezone: truncated name
      date: timezone: truncated name
      timezone status
      date: timezone: non-number x in name
      date: timezone: non-number - in name
      date: timezone: non-number 
      date: timezone: invalid transition time
      date: timezone: invalid transition time
      Thu Jan  1 00:00:00 ABC 1970
      date: timezone: invalid timezone local
      Thu Jan  1 00:00:00 ABC 1970
      date: timezone: truncated name
      date: timezone: file does not exist: '/env/timezone'
      usage: date [-itun] [-f fmt] [seconds]
      usage: date [-itun] [-f fmt] [seconds]
      usage: date [-itun] [-f fmt] [seconds]
      usage status
      date: garbled format YYY
      date: garbled format MMMMM
      date: garbled format DDD
      date: garbled format oo
      date: garbled format WWWW
      date: garbled format HHH
      garbled status
      date: garbled format tttt
      date: garbled format uuuuu
      date: garbled format nnnnnnn
      date: garbled format AA
      date: garbled format aa
      date: garbled format [abc
      date: garbled format hhh
      date: garbled format mmm
      date: garbled format sss
      0
      0
      end
      """

  @FOG_RC_RUN_280
  Scenario: date reads the time now from the clock, in the zone init copies from /adm/timezone/local, which a first boot makes GMT
    Given 9front's clock and /adm/timezone/local are its own, so this runs on Fog alone
    And the clock reads 1700000000
    When rc runs the script
      """
      cp /adm/timezone/local /env/timezone
      date
      date -n
      date -t
      cat /env/timezone
      cmp /adm/timezone/GMT /adm/timezone/local && echo local is GMT
      """
    Then it prints
      """
      Tue Nov 14 22:13:20 GMT 2023
      1700000000
      2023-11-14T22:13:20+00:00
      GMT 0 GMT 0
      0

      local is GMT
      """

  @FOG_RC_RUN_281
  Scenario: ps prints a line for each process in /proc from its status, with its note group, real time, priorities or arguments
    When rc runs the script
      """
      mkdir -p /tmp/p/1 /tmp/p/20 /tmp/p/3 /tmp/p/400 /tmp/p/5 /tmp/p/6 /tmp/p/7 /tmp/p/0x
      echo 'rc glenda Await 1000 2000 3723000 0 0 0 512 10 13' >/tmp/p/1/status
      echo 1 >/tmp/p/1/noteid
      echo -n 'rc -i' >/tmp/p/1/args
      echo '''long text'' averyveryverylonguser Semacquire 4000000000 61000 90061000 0 0 0 4294967295 1 2' >/tmp/p/20/status
      echo 123456789012 >/tmp/p/20/noteid
      echo 'cat
      x' >/tmp/p/20/args
      echo 'few fields 1 2 3' >/tmp/p/3/status
      echo 'sleep none Sleep 0x10 010 59999 0 0 0 -1 99 100' >/tmp/p/400/status
      touch /tmp/p/400/args
      echo 'zero glenda Pread 0 0 0 0 0 0 0 0 0' >/tmp/p/0x/status
      echo abc >/tmp/p/0x/noteid
      echo 'a b c d e f g h i j k l m n o p q r' >/tmp/p/7/status
      bind /tmp/p /proc
      ps
      ps -a
      ps -n
      ps -r
      ps -p
      ps -anrp
      ps -x
      mkdir /tmp/e
      bind /tmp/e /proc
      ps
      ~ $status 'ps '[0-9]*': empty' && echo empty status
      mkdir /tmp/x; chmod 000 /tmp/x; bind /tmp/x /proc
      ps
      ~ $status 'ps '[0-9]*': /proc' && echo proc status
      echo end
      """
    Then it prints
      """
      glenda           0x    0:00   0:00        0K Pread    zero
      glenda            1    0:01   0:02      512K Await    rc
      b                 7    0:00   0:00        0K c        a
      averyveryverylonguser       20 66666:40   1:01  4294967295K Semacqui long text
      none            400    0:00   0:00  4294967295K Sleep    sleep
      glenda           0x    0:00   0:00        0K Pread    zero ?
      glenda            1    0:01   0:02      512K Await    rc -i
      b                 7    0:00   0:00        0K c        a ?
      averyveryverylonguser       20 66666:40   1:01  4294967295K Semacqui cat x 
      none            400    0:00   0:00  4294967295K Sleep    sleep
      glenda           0x       0    0:00   0:00        0K Pread    zero
      glenda            1       1    0:01   0:02      512K Await    rc
      b                 7        ?    0:00   0:00        0K c        a
      averyveryverylonguser       20 2147483647 66666:40   1:01  4294967295K Semacqui long text
      none            400        ?    0:00   0:00  4294967295K Sleep    sleep
      glenda           0x        0:00    0:00   0:00        0K Pread    zero
      glenda            1     1:02:03    0:01   0:02      512K Await    rc
      b                 7        0:00    0:00   0:00        0K c        a
      averyveryverylonguser       20  1:01:01:01 66666:40   1:01  4294967295K Semacqui long text
      none            400        0:59    0:00   0:00  4294967295K Sleep    sleep
      glenda           0x    0:00   0:00   0  0       0K Pread    zero
      glenda            1    0:01   0:02  10 13     512K Await    rc
      b                 7    0:00   0:00   0  0       0K c        a
      averyveryverylonguser       20 66666:40   1:01   1  2 4294967295K Semacqui long text
      none            400    0:00   0:00  99 100 4294967295K Sleep    sleep
      glenda           0x       0        0:00    0:00   0:00   0  0       0K Pread    zero ?
      glenda            1       1     1:02:03    0:01   0:02  10 13     512K Await    rc -i
      b                 7        ?        0:00    0:00   0:00   0  0       0K c        a ?
      averyveryverylonguser       20 2147483647  1:01:01:01 66666:40   1:01   1  2 4294967295K Semacqui cat x 
      none            400        ?        0:59    0:00   0:00  99 100 4294967295K Sleep    sleep
      glenda           0x    0:00   0:00        0K Pread    zero
      glenda            1    0:01   0:02      512K Await    rc
      b                 7    0:00   0:00        0K c        a
      averyveryverylonguser       20 66666:40   1:01  4294967295K Semacqui long text
      none            400    0:00   0:00  4294967295K Sleep    sleep
      ps: empty directory /proc
      empty status
      ps: /proc: error: permission denied
      proc status
      end
      """

  @FOG_RC_RUN_282
  Scenario: A process's status gives its text, user, the call it is in, its real time from its fork and its priorities
    Given 9front's processes and clock are its own, so this runs on Fog alone
    When rc runs the script
      """
      fn mask { sed 's/ +[0-9]+( +0 +0 +0 +0 +10 +10)$/ N\1/; s/^glenda +[0-9]+ /glenda N /' }
      while(! grep '^rc +glenda +Await ' /proc/$pid/status >/tmp/st) sleep 0
      mask </tmp/st
      sleep 3600 &
      while(! grep -s '^sleep +glenda +Sleep ' /proc/$apid/status) sleep 0
      cat /proc/$apid/status | mask
      ps >/tmp/ps; ps -a >/tmp/psa
      grep ' Await +rc$' /tmp/ps | mask
      grep 'sleep 3600$' /tmp/psa | mask
      echo kill >/proc/$apid/note
      wait
      """
    Then it prints
      """
      rc                          glenda                      Await                 0           0 N           0           0           0           0          10          10
      sleep                       glenda                      Sleep                 0           0 N           0           0           0           0          10          10
      glenda N    0:00   0:00        0K Await    rc
      glenda N    0:00   0:00        0K Sleep    sleep 3600
      """

  @FOG_RC_RUN_283
  Scenario: diff prints the changes between files, as ed's commands or with context, and between directories
    When rc runs the script
      """
      mkdir /tmp/diffs; cd /tmp/diffs
      seq 1 10 >a
      {seq 1 4; echo five; seq 6 7; seq 9 10; echo eleven} >b
      diff a b
      ~ $status 'diff '[0-9]*': some' && echo some status
      diff a a && echo same status
      diff -e a b; diff -f a b; diff -n a b; diff -c a b; diff -a a b; diff -u a b
      seq 1 30 >c; {seq 1 2; echo x; seq 4 12; echo y; seq 14 27; echo z; seq 29 30} >d
      diff -c c d; diff -u c d; diff -e c d
      diff b a
      echo -n tail >e; echo tail >f; diff e f; diff f e; diff -u e f
      touch empty; diff empty a; diff a empty; diff -u empty a; diff -e a empty
      echo 'a  b   c' >s1; echo 'a b c ' >s2; echo 'abc' >s3
      diff s1 s2; diff -b s1 s2; diff -w s1 s3; diff -b s1 s3
      cat a | diff - b
      diff /dev/null b
      echo 'binary file' >bin1; echo 'binary filf' >bin2; cp bin1 bin3
      diff a bin1; diff bin1 bin2; diff bin1 bin3; diff bin1 a
      ~ $status '' && echo binary status
      mkdir -p d1/sub d2/sub d1/only1 d2/x
      cp a d1/a; cp b d2/a; cp a d1/same; cp a d2/same; echo 1 >d1/sub/f; echo 2 >d2/sub/f; echo o >d1/one; echo t >d2/two
      diff d1 d2
      diff -r d1 d2
      diff -e d1 d2
      diff -u d1 d2
      diff a d2
      diff d2 b
      diff a b d2
      diff d1 b
      diff a b c
      diff a
      diff -x a b
      diff -h a b
      ~ $status 'diff '[0-9]*': usage' && echo usage status
      diff nonexistent a
      diff a nonexistent
      seq 1 2000 | tr -d '\012' >l1; {cat l1; echo} >l2
      diff l1 l2 && echo long lines same
      {echo a; cat l1; echo} >l5; echo b >l6; diff l5 l6 | wc -c; diff l5 l6 | sed 1q
      {echo a; echo b; echo c} >m1; {echo c; echo b; echo a} >m2; diff m1 m2; diff -e m1 m2
      echo x >d2/-; cat a | diff - a d2
      mkdir d3; chmod 000 d3; diff d1 d3
      {echo aae; echo baa} >ca; echo baa >cb; diff ca cb; {echo baa; echo aae} >cc; diff cc cb
      {echo x; echo aae; echo y} >ce; {echo x; echo baa; echo aae; echo y} >cf; diff ce cf; diff cf ce
      {echo 'a a e'; echo b a a} >cg; echo 'baa' >ch; diff -w cg ch; diff -b cg ch; diff -b cf ce
      {echo 'p  q'; echo r; echo 's  t'} >w1; {echo 'p q'; echo s; echo 's t'} >w2; diff -b w1 w2; diff -w w1 w2
      diff -m a b
      mkdir -p n1/x/y/z n2/x/y/z; echo 1 >n1/x/y/z/f; echo 2 >n2/x/y/z/f; diff -r n1 n2; diff n1 n2
      x=`{awk 'BEGIN { for (i = 0; i < 510; i++) printf "./" }'}; diff -r $x^d1 d2 >[2=1] | wc -c
      diff /nonesuch a d2
      diff - a <[0=]
      diff - a >[0]/tmp/diffs/wo
      diff /proc/$pid/notepg a >[2=1] | sed 's/[0-9]+/N/g'
      """
    Then it prints
      """
      5c5
      < 5
      ---
      > five
      8d7
      < 8
      10a10
      > eleven
      some status
      same status
      10a
      eleven
      .
      8d
      5c
      five
      .
      c5
      five
      .
      d8
      a10
      eleven
      .
      a:5 c b:5
      < 5
      ---
      > five
      a:8 d b:7
      < 8
      a:10 a b:10
      > eleven
      a:2,10 - b:2,10
        2
        3
        4
      - 5
      + five
        6
        7
      - 8
        9
        10
      + eleven
      a:1,10 - b:1,10
        1
        2
        3
        4
      - 5
      + five
        6
        7
      - 8
        9
        10
      + eleven
      --- a
      +++ b
      @@ -2,9 +2,9 @@
       2
       3
       4
      -5
      +five
       6
       7
      -8
       9
       10
      +eleven
      c:1,6 - d:1,6
        1
        2
      - 3
      + x
        4
        5
        6
      c:10,16 - d:10,16
        10
        11
        12
      - 13
      + y
        14
        15
        16
      c:25,30 - d:25,30
        25
        26
        27
      - 28
      + z
        29
        30
      --- c
      +++ d
      @@ -1,6 +1,6 @@
       1
       2
      -3
      +x
       4
       5
       6
      @@ -10,7 +10,7 @@
       10
       11
       12
      -13
      +y
       14
       15
       16
      @@ -25,6 +25,6 @@
       25
       26
       27
      -28
      +z
       29
       30
      28c
      z
      .
      13c
      y
      .
      3c
      x
      .
      5c5
      < five
      ---
      > 5
      7a8
      > 8
      10d10
      < eleven
      1c1
      < tail
      \ No newline at end of file
      ---
      > tail
      1c1
      < tail
      ---
      > tail
      \ No newline at end of file
      --- e
      +++ f
      @@ -1,1 +1,1 @@
      -tail
      \ No newline at end of file
      +tail
      0a1,10
      > 1
      > 2
      > 3
      > 4
      > 5
      > 6
      > 7
      > 8
      > 9
      > 10
      1,10d0
      < 1
      < 2
      < 3
      < 4
      < 5
      < 6
      < 7
      < 8
      < 9
      < 10
      --- empty
      +++ a
      @@ -1,0 +1,10 @@
      +1
      +2
      +3
      +4
      +5
      +6
      +7
      +8
      +9
      +10
      1,10d
      1c1
      < a  b   c
      ---
      > a b c 
      1c1
      < a  b   c
      ---
      > abc
      diff: can't stat -
      0a1,10
      > 1
      > 2
      > 3
      > 4
      > five
      > 6
      > 7
      > 9
      > 10
      > eleven
      binary files a bin1 differ
      binary files bin1 bin2 differ
      binary files bin1 a differ
      binary status
      diff d1/a d2/a
      5c5
      < 5
      ---
      > five
      8d7
      < 8
      10a10
      > eleven
      Only in d1: one
      Only in d1: only1
      Common subdirectories: d1/sub and d2/sub
      Only in d2: two
      Only in d2: x
      diff d1/a d2/a
      5c5
      < 5
      ---
      > five
      8d7
      < 8
      10a10
      > eleven
      Only in d1: one
      Only in d1: only1
      diff d1/sub/f d2/sub/f
      1c1
      < 1
      ---
      > 2
      Only in d2: two
      Only in d2: x
      diff -e d1/a d2/a
      10a
      eleven
      .
      8d
      5c
      five
      .
      Common subdirectories: d1/sub and d2/sub
      diff -u d1/a d2/a
      --- d1/a
      +++ d2/a
      @@ -2,9 +2,9 @@
       2
       3
       4
      -5
      +five
       6
       7
      -8
       9
       10
      +eleven
      Common subdirectories: d1/sub and d2/sub
      5c5
      < 5
      ---
      > five
      8d7
      < 8
      10a10
      > eleven
      diff: cannot open d2/b: file does not exist: 'd2/b'
      diff: cannot open d2/b: file does not exist: 'd2/b'
      diff a d2
      5c5
      < 5
      ---
      > five
      8d7
      < 8
      10a10
      > eleven
      diff: cannot open d1/b: file does not exist: 'd1/b'
      diff: not directory: c
      usage: diff [-abcefmnrw] file1 ... file2
      usage: diff [-abcefmnrw] file1 ... file2
      usage: diff [-abcefmnrw] file1 ... file2
      usage status
      diff: can't stat nonexistent
      diff: can't stat nonexistent
      long lines same
         4144
      1,2c1
      1,2d0
      < a
      < b
      3a2,3
      > b
      > a
      3a
      b
      a
      .
      1,2d
      diff - d2
      1,10c1
      < 1
      < 2
      < 3
      < 4
      < 5
      < 6
      < 7
      < 8
      < 9
      < 10
      ---
      > x
      diff a d2
      5c5
      < 5
      ---
      > five
      8d7
      < 8
      10a10
      > eleven
      diff: can't open d3: permission denied: 'd3'
      Only in d1: a
      Only in d1: one
      Only in d1: only1
      Only in d1: same
      Only in d1: sub
      1,2c1
      < aae
      < baa
      ---
      > baa
      2d1
      < aae
      2c2,3
      < aae
      ---
      > baa
      > aae
      2,3c2
      < baa
      < aae
      ---
      > aae
      1,2c1
      < a a e
      < b a a
      ---
      > baa
      1,2c1
      < a a e
      < b a a
      ---
      > baa
      2,3c2
      < baa
      < aae
      ---
      > aae
      2c2
      < r
      ---
      > s
      2c2
      < r
      ---
      > s
      diff a b
      5c5
      < 5
      ---
      > five
      8d7
      < 8
      10a10
      > eleven
      diff n1/x/y/z/f n2/x/y/z/f
      1c1
      < 1
      ---
      > 2
      Common subdirectories: n1/x and n2/x
         4195
      diff: cannot stat /nonesuch: file does not exist: '/nonesuch'
      diff: can't stat -
      diff: can't stat -
      diff: cannot open /proc/N/notepg: permission denied: '/proc/N/notepg'
      """

  @FOG_RC_RUN_284
  Scenario: sort orders lines by keys built from their fields as its flags say, in parts merged from temporary files past -l
    When rc runs the script
      """
      mkdir /tmp/sorts; cd /tmp/sorts
      {echo banana; echo apple; echo Cherry; echo apple; echo 10; echo 9; echo -3; echo ' b'; echo 'a b'; echo 'a	b'} >w
      sort w; sort -r w; sort -u w; sort -f w; sort -n w; sort -nr w
      sort -d w; sort -i w; sort -w w; sort -b w; sort -fu w
      seq 1 30 | sort | sed 12q; seq 1 30 | sort -n | sed 3q; seq 1 30 | sort -rn | sed 3q; seq 1 40 | sort -r | sed 5q
      {echo 'b 2 x'; echo 'a 10 y'; echo 'c 1 z'; echo 'a 2 w'} >f
      sort +1 f; sort +1n f; sort -k2n f; sort -k2,2n -k1,1 f; sort +1 -2 f; sort -k3 f; sort -k1.2 f; sort '-t ' -k3 f; sort +0.1 f; sort -k2b,2 f; sort +1b -2 f
      {echo 'x:3:c'; echo 'y:1:b'; echo 'z:2:a'; echo 'w'} >t; sort -t: +1n t; sort -t: -k2 t; sort -t: -k3,3 t; sort -t: +2 -3 t
      {echo 'a·2'; echo 'b·1'} >u; sort -t· +1 u
      {echo 1e3; echo 2.5; echo -0; echo 0.0; echo .5; echo 1.50; echo 007; echo 1e-1; echo '  3'; echo +4; echo -2.5e1; echo abc; echo 1e; echo 2e+1; echo -.25; echo 10.000} >n
      sort -n n; sort -g n; sort -gr n; sort -nr n
      {echo 'Mar x'; echo 'jan y'; echo 'DEC z'; echo 'foo'; echo ' feb'; echo 'ma'} >m; sort -M m; sort -Mr m
      {echo 'éclair'; echo 'eclair'; echo 'Ebony'; echo 'zed'; echo 'Ève'; echo '日本'} >l; sort l; sort -f l; sort -d l; sort -df l; sort -i l; sort -r l; sort -fr l; sort -dr l
      sort -u -k1,1 f; sort -u +0 -1 f
      sort -c w; ~ $status 'sort '[0-9]*': order' && echo order status
      sort w >sw; sort -c sw && echo sorted; sort -cu sw
      sort -o out w; cat out; sort -o w w; cat w
      seq 1 25 | sort -l 2 -T /tmp/sorts | sed 4q; ls /tmp/sorts | grep -c '^sort\.'
      seq 1 25 | sort -l 0 -r | sed 2q; seq 1 12 | sort -l 1 -u -n | sed 2q
      sort -v -k2n f; sort -vM m >/dev/null; sort -v +1.1b -2.3 -c -u f; sort -vfrd -l 5 -o /dev/null f
      echo -n last | sort; seq 1 10000 | tr -d '\012' | sort | wc -c
      echo stdin | sort -- f; echo stdin2 | sort - f
      sort /nonesuch; sort -x; sort +x; sort -k0 f; sort -k1.0 f; sort -wr f; sort -nM f; sort -c w f; sort -k1q f
      sort -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 -k1 f
      sort -t'
      ' f; ~ $status 'sort '[0-9]*': rob' && echo rob status
      sort -k1 -r f; sort -l 1 -T /nonexistent f >[2=1] | sed 's/sort\.[0-9]+\./sort.N./'
      sort -T /aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa -l 1 f
      sort -o /nonexistent/x f
      sort -m -k 2 f; sort -t f; sort -o; sort -k
      """
    Then it prints
      """
       b
      -3
      10
      9
      Cherry
      a	b
      a b
      apple
      apple
      banana
      banana
      apple
      apple
      a b
      a	b
      Cherry
      9
      10
      -3
       b
       b
      -3
      10
      9
      Cherry
      a	b
      a b
      apple
      banana
       b
      -3
      10
      9
      a	b
      a b
      apple
      apple
      banana
      Cherry
      -3
      banana
      apple
      Cherry
      apple
       b
      a b
      a	b
      9
      10
      10
      9
      banana
      apple
      Cherry
      apple
       b
      a b
      a	b
      -3
       b
      10
      -3
      9
      Cherry
      a	b
      a b
      apple
      apple
      banana
       b
      -3
      10
      9
      Cherry
      a b
      a	b
      apple
      apple
      banana
      -3
      10
      9
      Cherry
      a b
      a	b
      apple
      apple
       b
      banana
       b
      -3
      10
      9
      Cherry
      a	b
      a b
      apple
      apple
      banana
       b
      -3
      10
      9
      a	b
      a b
      apple
      banana
      Cherry
      1
      10
      11
      12
      13
      14
      15
      16
      17
      18
      19
      2
      1
      2
      3
      30
      29
      28
      9
      8
      7
      6
      5
      c 1 z
      a 10 y
      a 2 w
      b 2 x
      c 1 z
      a 2 w
      b 2 x
      a 10 y
      c 1 z
      a 2 w
      b 2 x
      a 10 y
      c 1 z
      a 2 w
      b 2 x
      a 10 y
      c 1 z
      a 10 y
      a 2 w
      b 2 x
      a 2 w
      b 2 x
      a 10 y
      c 1 z
      c 1 z
      a 10 y
      a 2 w
      b 2 x
      a 2 w
      b 2 x
      a 10 y
      c 1 z
      c 1 z
      a 10 y
      a 2 w
      b 2 x
      c 1 z
      a 10 y
      a 2 w
      b 2 x
      c 1 z
      a 10 y
      a 2 w
      b 2 x
      w
      y:1:b
      z:2:a
      x:3:c
      w
      y:1:b
      z:2:a
      x:3:c
      w
      z:2:a
      y:1:b
      x:3:c
      w
      z:2:a
      y:1:b
      x:3:c
      b·1
      a·2
      -2.5e1
      -.25
      abc
      -0
      0.0
      .5
      1e3
      1e-1
      1e
      1.50
      2e+1
      2.5
        3
      +4
      007
      10.000
      -2.5e1
      -.25
      abc
      -0
      0.0
      1e-1
      .5
      1e
      1.50
      2.5
        3
      +4
      007
      10.000
      2e+1
      1e3
      1e3
      2e+1
      10.000
      007
      +4
        3
      2.5
      1.50
      1e
      .5
      1e-1
      -0
      abc
      0.0
      -.25
      -2.5e1
      10.000
      007
      +4
        3
      2.5
      2e+1
      1.50
      1e3
      1e
      1e-1
      .5
      -0
      abc
      0.0
      -.25
      -2.5e1
      ma
      foo
      jan y
       feb
      Mar x
      DEC z
      DEC z
      Mar x
       feb
      jan y
      foo
      ma
      Ebony
      eclair
      zed
      Ève
      éclair
      日本
      Ebony
      éclair
      eclair
      Ève
      zed
      日本
      日本
      Ebony
      eclair
      zed
      Ève
      éclair
      日本
      Ebony
      éclair
      eclair
      Ève
      zed
      日本
      Ebony
      éclair
      eclair
      Ève
      zed
      日本
      éclair
      Ève
      zed
      eclair
      Ebony
      日本
      zed
      Ève
      éclair
      eclair
      Ebony
      éclair
      Ève
      zed
      eclair
      Ebony
      日本
      a 10 y
      b 2 x
      c 1 z
      a 10 y
      b 2 x
      c 1 z
      sort: -c file not in sort
      order status
      sorted
      sort: -c file not in sort
       b
      -3
      10
      9
      Cherry
      a	b
      a b
      apple
      apple
      banana
       b
      -3
      10
      9
      Cherry
      a	b
      a b
      apple
      apple
      banana
      1
      10
      11
      12
      0
      9
      8
      1
      2
      sort +1.* -*.*n
      b 2 x
       30 40 41 32 00
       62 20 32 20 78 00
      a 10 y
       30 40 42 31 00
       61 20 31 30 20 79 00
      c 1 z
       30 40 41 31 00
       63 20 31 20 7a 00
      a 2 w
       30 40 41 32 00
       61 20 32 20 77 00
      =========
      c 1 z
      a 2 w
      b 2 x
      a 10 y
      	 01 01 01 01 01 01 01 01 01 00 01 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 00 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 01 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 01 01 01 01 01
      	 01 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      	 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01 01
      sort -M
      Mar x
       0c 00
      jan y
       0a 00
      DEC z
       15 00
      foo
       09 00
       feb
       0b 00
      ma
       00
      =========
      sort +1.1b -2.3 -c -u
      b 2 x
       20 78 00
      a 10 y
       30 20 79 00
      c 1 z
       20 7a 00
      sort: -c file not in sort
      	 00 00 00 00 00 00 00 00 00 f6 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 df 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 cf ce cd cc cb ca c9 c8 c7 c6 00 00 00 00 00 00
      	 00 be bd bc bb ba b9 b8 b7 b6 b5 b4 b3 b2 b1 b0
      	 af ae ad ac ab aa a9 a8 a7 a6 a5 00 00 00 00 00
      	 00 be bd bc bb ba b9 b8 b7 b6 b5 b4 b3 b2 b1 b0
      	 af ae ad ac ab aa a9 a8 a7 a6 a5 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f 00 4f 55 55 55 55 59 00 00
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f 00 4f 55 55 55 55 59 00 00
      sort -d -f -r -o /dev/null -l 5
      b 2 x
       bd df cd df a7 ff
      a 10 y
       be df ce cf df a6 ff
      c 1 z
       bc df ce df a5 ff
      a 2 w
       be df cd df a8 ff
      =========
      sort: newline added
      last
      sort: newline added
        38895
      a 10 y
      a 2 w
      b 2 x
      c 1 z
      stdin
      a 10 y
      a 2 w
      b 2 x
      c 1 z
      stdin2
      sort: open /nonesuch: file does not exist: '/nonesuch'
      sort: unknown option: -x
      sort: unknown option: +x
      sort: field offset must be positive
      sort: character offset must be positive
      sort: illegal combination of flags: 300
      sort: illegal combination of flags: c0
      sort: -c can have at most one input file
      sort: unknown option: field.q
      sort: too many fields specified
      aw come on, rob
      rob status
      sort: global field set after -k
      c 1 z
      b 2 x
      a 2 w
      a 10 y
      sort: create /nonexistent/sort.N.0000: file does not exist: '/nonexistent'
      temp file directory name is too long: /aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
      sort: create /nonexistent/x: file does not exist: '/nonexistent'
      c 1 z
      a 10 y
      a 2 w
      b 2 x
      """

  @FOG_RC_RUN_285
  Scenario: awk runs programs as 9front's does, its options, formats, pipes and errors
    When rc runs the script
      """
      mkdir /tmp/awks; cd /tmp/awks
      awk 'BEGIN { print 100000000000000000000, 1e400, 0*1e400, -0, 0.1+0.2, 1/3, 123456789012, 2^53+1, 017, 0x1f, 1e-5, .5e1 }'
      awk 'BEGIN { OFMT = "%.2f"; CONVFMT = "%.3f"; x = 3.14159; print x, x ""; y = 10; print y "" }'
      awk 'BEGIN { printf "%d|%5.1f|%-6s|%x|%o|%u|%c|%c|%c|%e|%G|%i|%5%|%s\n", -3.9, 2.25, "ab", 255, 8, -1, "hello", 256, "", 12345.678, 0.0001, 7, "end" }'
      awk 'BEGIN { printf "%q %q %q\n", "a b", "plain", "it''s"; printf "%*d|%-*d|\n", 5, 42, 4, 7; printf "%z\n", 1 }'
      awk 'BEGIN { srand(42); print rand(), rand(); print srand(7), int(rand()*1000) }'
      awk 'BEGIN { print length("héllo"), substr("héllo", 2, 2), index("héllo", "l"), toupper("héllo"), utf(233), match("xéy", /é/), RSTART, RLENGTH }'
      echo 'a b c' | awk '{ $5 = "e"; print; print NF; NF = 2; print; $0 = "x  y"; print $2, NF }'
      {echo l1; echo l2; echo l3} >f; awk 'NR == 1 { while ((getline line < "f") > 0) print "got", line; close("f") } { print FILENAME, FNR, $0 }' f
      awk 'BEGIN { while (("echo one; echo two" | getline x) > 0) print "<" x ">"; print system("exit 3"), system("") }'
      awk 'BEGIN { print "to sort" | "sort"; print "a to sort" | "sort"; close("sort"); print "after" }'
      {echo a:1; echo b:2} >colons; awk -F: -v 'x=5' '{ print $2 + x }' colons
      awk -v 'y=a\tb' 'BEGIN { print y; print ARGC, ARGV[1], ARGV[2] }' 'v=1' f
      awk '{ print v, $0 }' 'v=1' f 'v=2' f
      awk -Ft 'BEGIN { print FS == "\t" }'
      awk 'BEGIN { exit 3 }'; echo $status | sed 's/ [0-9]+:/ N:/'
      awk 'BEGIN { exit "msg" }'; echo $status | sed 's/ [0-9]+:/ N:/'
      awk '{ print; nextfile }' f f
      awk 'BEGIN { a["x"]; a["y"]; delete a["x"]; for (k in a) print k; print length(a); split("", a); print length(a) }'
      awk 'BEGIN { x[1,2] = 3; for (k in x) { split(k, p, SUBSEP); print p[1], p[2] } ; if ((1,2) in x) print "in" }'
      awk 'function g(a) { a["k"] = 1 } BEGIN { g(arr); print arr["k"]; print substr("hello", 0), substr("hello", -1, 3), substr("hello", 4, 100) }'
      awk 'BEGIN { print 1; print 2 > "/dev/stderr"; print 3 }'
      awk 'BEGIN { getline; print "first:", $0; getline x; print "second:", x }' f
      awk 'BEGIN { print length() }' 
      awk '/l2/,/l3/ { print "range", $0 }' f
      awk 'BEGIN { print index("abc", ""), "" < "a", 2 < 10, "2" < "10", $1 }'
      awk 'BEGIN { printf "%s %s\n", "only" }'
      awk 'BEGIN { x = 1/0 }'
      awk 'BEGIN { print log(-1), exp(1000), sqrt(-4), log(0), int(1e300); printf "%d\n", 1e300 }'
      awk 'BEGIN { print }  x y {'
      awk 'BEGIN { print "unterminated }'
      awk 'BEGIN { print $(-1) }'
      awk 'BEGIN { getline x < "nonexistent"; print "r", (getline x < "nonexistent") }'
      awk 'BEGIN { f(1) }'
      awk 'function f(a, a) { } BEGIN { }'
      awk 'BEGIN { next }'
      awk '{ print }' nonexistent
      awk
      awk -f
      awk -f nonexistent
      awk -z 'BEGIN { print "z" }'
      awk 'BEGIN { print "x" > "" }'
      awk 'BEGIN { print substr("abc", 2) ; print 1==1.0, "a" ~ "^a$", "abc" ~ /b/ }'
      echo 'one two' | awk '{ sub(/o/, "[&]"); print; gsub(/o|t/, "\\&"); print; n = gsub(//, "-"); print n, $0 }'
      awk 'BEGIN { s = "aaa"; print gsub(/a*/, "X", s), s; t = "hello"; print gsub(/l*/, "-", t), t }'
      {echo; echo p1 l1; echo p1 l2; echo; echo; echo p2 l1} >paras; awk 'BEGIN { RS = ""; } { print NR": "$0 }' paras
      echo 'a;b;c' | awk 'BEGIN { RS = ";" } { print NR, $0 }'
      echo end
      """
    Then it prints
      """
      awk: syntax error at line 1
       context is
      	BEGIN { print 100000000000000000000, >>>  1e400 <<< , 0*1e400, -0, 0.1+0.2, 1/3, 123456789012, 2^53+1, 017, 0x1f, 1e-5, .5e1 }
      awk: illegal statement at line 1
      3.142 3.142
      10
      -3|  2.3|ab    |ff|10|4294967295|h|Ā||1.234568e+04|0.0001|7|    %|end
      'a b' plain 'it''s'
         42|7   |
      %z1
      awk: weird printf conversion %z
       source line 1
      0.455925 0.251632
      42 242
      5 él 3 HÉLLO é 2 2 1
      a b c  e
      5
      a b c  e
      y 2
      got l1
      got l2
      got l3
      f 1 l1
      f 2 l2
      f 3 l3
      <one>
      <two>
      1 0
      a to sort
      to sort
      after
      6
      7
      a	b
      3 v=1 f
      1 l1
      1 l2
      1 l3
      2 l1
      2 l2
      2 l3
      awk: syntax error at line 1
       context is
      	BEGIN { print FS >>>  == <<< 
      awk: illegal statement at line 1
      awk N: error
      awk N: msg
      l1
      l1
      y
      1
      0
      1 2
      in
      1
      hello hel lo
      1
      2
      3
      first: l1
      second: l2
      0
      range l2
      range l3
      awk: syntax error at line 1
       context is
      	BEGIN { print index("abc", ""), "" >>>  < <<<  "a", 2 < 10, "2" < "10", $1 }
      awk: illegal statement at line 1
      awk: not enough args in printf(%s %s
      )
       source line 1
      awk: division by zero
       source line 1
      1 1 1 1 1e+300
      -2147483648
      awk: log argument out of domain
       source line 1
      awk: exp result out of range
       source line 1
      awk: sqrt argument out of domain
       source line 1
      awk: log argument out of domain
       source line 1
      awk: syntax error at line 1
       context is
      	 >>>  <<< 
      awk: illegal statement at line 1
      	missing }
      awk: non-terminated string unterminat... at line 1
       context is
      	 >>>  <<< 
      awk: syntax error at line 2
      awk: illegal statement at line 2
      	missing }
      awk: trying to access field -1
       source line 1
      r -1
      awk: calling undefined function f
       source line 1
      awk: duplicate argument a at line 1 in function f
       context is
      	function f(a, >>>  a <<< ) { } BEGIN { }
      awk: syntax error at line 1 in function f
      awk: bailing out at line 1 in function f
      awk: illegal break, continue, next or nextfile from BEGIN
       source line 1
      awk: can't open file nonexistent
       source line 1
      usage: awk [-F fieldsep] [-d] [-mf n] [-mr n] [-safe] [-v var=value] [-f programfile | 'program'] [file ...]
      awk: no program filename

      awk: can't open file nonexistent
       source nonexistent:1
       context is
      	 >>>  <<< 
      z
      awk: unknown option -z ignored

      awk: null file name in print or getline
       source line 1
      awk: syntax error at line 1
       context is
      	BEGIN { print substr("abc", 2) ; print >>>  1== <<< 
      awk: illegal statement at line 1
      [o]ne two
      [&]ne &w&
      10 -[-&-]-n-e- -&-w-&-
      1 X
      4 -h-e-o-
      1: p1 l1
      p1 l2
      2: p2 l1
      1 a
      2 b
      3 c

      end
      """

  @FOG_RC_RUN_286
  Scenario: awk dies of an overflow, as 9front's floating point traps it, its output flushed and its warnings not
    Given 9front's trap gives its registers' addresses, which Fog has none of, so this runs on Fog alone
    When rc runs the script
      """
      awk 'BEGIN { print exp(1000); print "before"; x = 2^2000; print "after" }'
      echo $status | sed 's/ [0-9]+:/ N:/'
      awk 'BEGIN { x = 1e308; x *= 10 }'
      awk 'BEGIN { print 1e308 + 1e308 }'
      awk 'BEGIN { print -1e308 - 1e308 }'
      awk 'BEGIN { print 1e308 / 1e-10 }'
      awk 'BEGIN { x = 10; x ^= 400 }'
      awk 'BEGIN { x = 1e308; x += 1e308 }'
      awk 'BEGIN { x = 1e308; x -= -1e308 }'
      awk 'BEGIN { x = 1e308; x /= 1e-10 }'
      awk 'BEGIN { print 3^3, 2^0.5, 10^-2, (-2)^3; x = 2; x ^= 10; print x }'
      """
    Then it prints
      """
      1
      before
      sys: fp: numeric overflow
      awk N: sys: fp: numeric overflow
      sys: fp: numeric overflow
      sys: fp: numeric overflow
      sys: fp: numeric overflow
      sys: fp: numeric overflow
      sys: fp: numeric overflow
      sys: fp: numeric overflow
      sys: fp: numeric overflow
      sys: fp: numeric overflow
      27 1.41421 0.01 -8
      1024
      """

  @FOG_RC_RUN_331
  Scenario: awk dies of the fault past its stack where a function recurses deeper than 9front's stack lets it, what it buffered lost
    Given 9front's trap gives its registers' addresses, which Fog has none of, so this runs on Fog alone
    When rc runs the script
      """
      fn s { awk -v 'n='$1 'function s(n) { return n == 0 ? 0 : n + s(n - 1) } BEGIN { print n, s(n) }' }
      s 11780
      s 11781 >[2]/tmp/err
      echo $status | sed 's/ [0-9]+:/ N:/'
      sed 's/ [0-9]+:/ N:/' /tmp/err
      awk 'function s(n) { return n == 0 ? 0 : n + s(n - 1) } BEGIN { print "before"; printf "unflushed "; print s(20000) }' >[2]/dev/null
      awk 'function t(n) { if (n == 0) return 0; x = t(n - 1); return x + 1 } BEGIN { print t(14264) }'
      """
    Then it prints
      """
      11780 69390090
      awk N: sys: trap: fault write
      awk N: suicide: sys: trap: fault write
      before
      14264
      """

  @FOG_RC_RUN_287
  Scenario: grep's classes are ranges of runes as byte ranges, sorted and merged, its alternations tables of bytes, and its pattern files read line by line
    When rc runs the script
      """
      mkdir /tmp/gr; cd /tmp/gr
      for(c in a b c d e f g h i x y z - '^' ']' '\' é ÿ Ā ſ ƀ ߿ ࠀ ỿ Ẁ  𐀀 ab abc abbc ac abd) echo $c >>ch
      echo -n D | tr D '\177' >>ch; echo >>ch
      fn g { grep $* ch | tr '\012' ' '; echo }
      g '[a-c]'; g '[^a]'; g '[^a-bc-d]'; g '[\]]'; g '[a\-z]'; g '[a-]'; g '[a-\z]'; g '[x-zb-da-c]'; g '[a-dc-b]'; g '[^b-df-h]'
      g '[a-cd-f]'; g '[a-ec-f]'; g '[e-fa-b]'; g '[c-ca-b]'; g '[^x-z]'; g '[^-]'
      g '[é-ſ]'; g '[ÿ-Ā]'; g '[Ā-ƀ]'; g '[߿-ࠀ]'; g '[ỿ-Ẁ]'; g '[ࠀ-𐀀]'; g '[^Ā-𐀀]'; g '[-é]'; g '[a-ÿ]'
      g 'ab+c'; g 'ab?c'; g 'ab*c'; g '^a(b|c)$'; g 'a$'; g 'b$'
      g 'a|b|c|d|e|f|g'; g '^(a|b|c|d|e|f|g|x)$'; g -i 'A|B|C|D|E|F|G'; g 'ab|ac|ad|ae|af|ag|ah'
      g '[abcdefg]|x|y|z|-'
      echo abc | grep '^ab'; {echo ab; echo a; echo ba} | grep 'a$'
      grep 'a\' ch
      g -v '[a-z]'; g -c 'a'; g -n 'b'
      grep x ch /nonesuch; echo $status | sed 's/[0-9]+:/N:/'
      grep -h zzz ch ch; echo $status | sed 's/[0-9]+:/N:/'
      grep -n abc ch ch
      grep -l abc ch /nonesuch ch; grep -L abc ch
      echo abc | grep -e b
      grep -e; grep -f; echo $status | sed 's/[0-9]+:/N:/'
      grep '(a'; grep 'a)'; grep '[a'; grep '[a\'; grep ''; grep '*'
      echo 'x
      *a.
      b.' >pf; grep -f pf ch | tr '\012' ' '; echo
      echo 'a
      (b' >pf2; grep -f pf2 ch
      echo 'a\
      b' >pf3; grep -f pf3 ch | tr '\012' ' '; echo
      grep '[!"#$%&()*+,./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[_`abcdefghijklmnopqrstuvwxyz{|}~¡¢£¤¥¦§¨©ª«]' ch | sed 1q
      grep '[!"#$%&()*+,./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[_`abcdefghijklmnopqrstuvwxyz{|}~¡¢£¤¥¦§¨©ª]' ch | sed 1q
      echo end
      """
    Then it prints
      """
      a b c ab abc abbc ac abd 
      b c d e f g h i x y z - ^ ] \ é ÿ Ā ſ ƀ ߿ ࠀ ỿ Ẁ 𐀀 ab abc abbc ac abd  
      e f g h i x y z - ^ ] \ é ÿ Ā ſ ƀ ߿ ࠀ ỿ Ẁ 𐀀  
      ] 
      a z - ab abc abbc ac abd 
      a ab abc abbc ac abd 
      a b c d e f g h i x y z ab abc abbc ac abd 
      a b c d x y z ab abc abbc ac abd 
      a b c d ab abc abbc ac abd 
      a e i x y z - ^ ] \ é ÿ Ā ſ ƀ ߿ ࠀ ỿ Ẁ 𐀀 ab abc abbc ac abd  
      a b c d e f ab abc abbc ac abd 
      a b c d e f ab abc abbc ac abd 
      a b e f ab abc abbc ac abd 
      a b c ab abc abbc ac abd 
      a b c d e f g h i - ^ ] \ é ÿ Ā ſ ƀ ߿ ࠀ ỿ Ẁ 𐀀 ab abc abbc ac abd  
      a b c d e f g h i x y z ^ ] \ é ÿ Ā ſ ƀ ߿ ࠀ ỿ Ẁ 𐀀 ab abc abbc ac abd  
      é ÿ Ā ſ 
      ÿ Ā 
      Ā ſ ƀ 
      ߿ ࠀ 

      ࠀ ỿ Ẁ 𐀀 
      a b c d e f g h i x y z - ^ ] \ é ÿ ab abc abbc ac abd  
      - é 
      a b c d e f g h i x y z é ÿ ab abc abbc ac abd  
      abc abbc 
      abc ac 
      abc abbc ac 
      ab ac 
      a 
      b ab 
      a b c d e f g ab abc abbc ac abd 
      a b c d e f g x 
      a b c d e f g ab abc abbc ac abd 
      ab abc abbc ac abd 
      a b c d e f g x y z - ab abc abbc ac abd 
      abc
      a
      ba
      - ^ ] \ é ÿ Ā ſ ƀ ߿ ࠀ ỿ Ẁ 𐀀  
      6 
      2: b 27: ab 28: abc 29: abbc 31: abd 
      ch:x
      grep: can't open /nonesuch: file does not exist: '/nonesuch'

      grep N: no matches
      ch:28: abc
      ch:28: abc
      ch
      grep: can't open /nonesuch: file does not exist: '/nonesuch'
      ch
      abc
      usage: grep [-bchiLlnsv] [-e pattern] [-f patternfile] [file ...]
      usage: grep [-bchiLlnsv] [-e pattern] [-f patternfile] [file ...]
      grep N: usage
      grep: (a: syntax error
      grep: a): syntax error
      grep: [a: empty pattern
      grep: [a\: empty pattern
      grep: empty pattern
      grep: *: syntax error
      x abc abbc abd 
      grep: pf2:3: syntax error
      a b ab abc abbc ac abd 
      grep: internal error: class too big
      a
      end
      """

  @FOG_RC_RUN_288
  Scenario: grep shows the lines it found before a read failed, once it has said so
    Given a file server holding "notes" with "hello", on descriptor 3, whose reads after the first fail with "no reading"
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      grep l /tmp/fs/notes
      ~ $status '' && echo found
      """
    Then it prints
      """
      grep: read error on /tmp/fs/notes: no reading
      hello
      found
      """

  @FOG_RC_RUN_289
  Scenario: sed's limits, its labels and branches, its text, files and back references, and its errors, as 9front's sed has them
    When rc runs the script
      """
      rm -rf /tmp/sd; mkdir /tmp/sd; cd /tmp/sd
      seq 1 5 >f; echo abc >g
      fn x { awk 'BEGIN { for (i = 0; i < '$1'; i++) printf "x" }' }
      sed; echo status $status
      sed -e; sed -f; sed -x; sed -f /nonesuch
      sed p f >[1=]
      {echo '2{'; for(i in `{seq 1 21}) {echo 'a\'; echo x$i}; echo '}'} >ap
      sed -u -f ap f | sed 3q
      sed -f ap f | sed 3q
      {echo '2{'; for(i in `{seq 1 20}) {echo 'a\'; echo x$i}; echo '}'} >ap20; sed -f ap20 f | wc -l
      {echo '2{'; for(i in `{seq 1 21}) echo r g; echo '}'} >rp; sed -f rp f | sed 2q
      seq 1 510 | sed 's/.*/p/' >m510; sed -n -f m510 g | wc -l
      seq 1 511 | sed 's/.*/p/' >m511; sed -n -f m511 g | wc -l
      seq 1 512 | sed 's/.*/p/' >m512; sed -n -f m512 g | wc -l
      {seq 1 20 | sed 's/.*/{/'; echo p; seq 1 20 | sed 's/.*/}/'} >b20; sed -n -f b20 g
      seq 1 48 | sed 's/.*/:l&/' >l48; sed -f l48 g
      seq 1 49 | sed 's/.*/:l&/' >l49; sed -f l49 g
      seq 1 48 | sed 's/.*/bm&/' >j48; {cat j48; seq 1 48 | sed 's/.*/:m&/'} >j48b; sed -f j48b g
      seq 1 49 | sed 's/.*/bm&/' >j49; sed -f j49 g
      sed ':abcdefg' g; sed ':abcdefgh' g; sed 'babcdefgh' g; sed ':a;:a' g; sed 'bzz' g; sed ':' g; sed '1:a' g; sed ': a' g
      sed '}' g; sed '{' g; sed '1}' g; sed '{p;}' g; sed -n '/b/{p;p}' g
      sed 'a' g; sed '1,2a\
      x' g; sed 'a\
      one\
      	two\\three' g; sed '2,3c\
      gone' f; sed '$i\
      before' f; sed 'ahello' g
      sed 'r' g; sed 'r /nonesuch' g; sed '1r g' f | sed 3q; sed 'rg' g
      sed 'wsame' g; sed 'w /nonesuch/x' g; sed -n 'w out
      s/b/B/w out' g; cat out
      sed 'y/abc/xyz/' g; sed 'y/ab/x/' g; sed 'y/a\/b/x\/y/' g; sed 'y/abc' g; sed 'y/a
      b/xy/' g
      sed 's/b/B/g;s/a/A/p' g; sed -n 's/b/B/P' g; sed -g 's/[ab]/Z/' g; sed 's/\(a\)\(b\)/\2\1/' g; sed 's/a/\9/' g; sed 's//x/' g; sed 's/x/y' g; sed 's/a/b/q' g
      sed 's/'^`{x 511}^'/y/' g; sed 's/'^`{x 512}^'/y/' g; sed 's/a\nb/x/' g; sed 'N;s/\n/+/' f; sed 's/a/\n/' g; sed 's/b/[&][\&]/' g
      sed -n '10p' f; seq 1 12 | sed -n '10,11p'; sed -n '$p' f g; sed -n '/2/,/4/p' f; sed -n '0p' f; sed -n '3,1p' f; sed -n '2!p' f; sed -n '/x/,$p' f
      sed = g; sed -n '$=' f; sed -n 'l' g; x 100 | sed -n l; echo -n 'a	b' | tr a '\177' | sed -n l; echo 'héllo' | sed -n l
      sed 'n;d' f; sed '$!N;P;D' f; sed -n 'h;n;G;p' f; sed -n 'H;${x;p}' f; sed '2q' f; sed '2{a\
      after
      q}' f; sed -n 'x;p' f
      sed ':a;s/b/x/;ta' g; sed -n '/a/b skip
      p
      :skip
      =' g
      x 40000 | sed s/x/y/ | wc -c; x 20000 | sed 'h;G' | wc -c
      {echo '1{'; echo 'a\'; x 9997; echo; echo '}'} >t1; sed -f t1 g | wc -c
      {echo '1{'; echo 'a\'; x 9998; echo; echo '}'} >t2; sed -f t2 g | wc -c
      sed 's/a/'^`{x 9998}^'/' g | wc -c; sed 's/a/'^`{x 9999}^'/' g | wc -c
      sed -n p f /nonesuch g
      sed -e 'p' -f /dev/null f | wc -l; echo 's/a/A/' >pf; sed -f pf -e 's/b/B/' g
      echo end
      """
    Then it prints
      """
      status 
      sed: missing pattern
      sed: no pattern-file
      sed: Unknown flag: x
      sed: Cannot open pattern-file: /nonesuch

      sed: write error: fd out of range or not open
      sed: Too many appends after line 2
      1
      sed: Too many appends after line 2
      1
      sed: Too many appends after line 2
            1
      sed: Too many reads after line 2
      1
          510
          511
      sed: Too many commands, last: p
            0
      abc
      abc
      sed: Too many labels: :l49
      abc
      sed: Too many labels: bm49
      abc
      sed: Label too long: :abcdefgh
      sed: Label too long: babcdefgh
      sed: Duplicate labels: :a;:a
      sed: Undefined label: zz
      sed: : command garbled: :
      sed: No addresses allowed: 1:a
      abc
      sed: Too many }'s
      sed: Too many {'s
      sed: No addresses allowed: 1}
      abc
      abc
      sed: } command garbled: /b/{p;p}
      sed: a command garbled: a
      sed: Only one address allowed: 1,2a\
      x
      abc
      one
      two\three
      1
      gone
      4
      5
      1
      2
      3
      4
      before
      5
      sed: a command garbled: ahello
      sed: r command garbled: r
      abc
      1
      abc
      2
      sed: r command garbled: rg
      sed: w command garbled: wsame
      sed: Cannot create /nonesuch/x
      abc
      aBc
      xyz
      sed: y command garbled: y/ab/x/
      sed: y/ command garbled: y/a\/b/x\/y/
      sed: y command garbled: y/abc
      sed: y command garbled: y/a
      ABc
      ABc
      aBc
      ZZc
      abc
      sed: Invalid back reference \9
      sed: First RE may not be null
      sed: s command garbled: s/x/y
      sed: q command garbled: s/a/b/q
      abc
      abc
      abc
      1+2
      3+4

      bc
      a[b][&]c
      10
      11
      abc
      2
      3
      4
      sed: line number 0 is illegal
      3
      1
      3
      4
      5
      5
      abc
      xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\
      xxxxxxxxxxxxxxxxxxxxxxxxxxx
      \x007f\tb
      h\x00e9llo
      1
      3
      5
      1
      2
      3
      4
      5
      2
      1
      4
      3
      sed: } command garbled: H;${x;p}
      1
      2
      sed: } command garbled: q}

      1
      2
      3
      4
      axc
      1
      sed: Output line too long
            0
        32768
        10002
        10003
        10001
        10002
      sed: Can't open /nonesuch
      1
      2
      3
      4
      5
           10
      ABc
      end
      """

  @FOG_RC_RUN_290
  Scenario: sed keeps 120 files, its output among them, for its w commands and s///w, and says so of more
    Given 9front's kernel warns on its console of a process past 100 descriptors, and its sed faults after the first line of w's message, so this runs on Fog alone
    When rc runs the script
      """
      rm -rf /tmp/sd; mkdir /tmp/sd; cd /tmp/sd
      echo abc >g
      seq 1 119 | sed 's/.*/w \/tmp\/sd\/w&/' >w119; sed -f w119 g; echo $status
      seq 1 119 | sed 's/.*/s\/a\/a\/w \/tmp\/sd\/v&/' >v119; sed -f v119 g; echo $status
      seq 1 120 | sed 's/.*/s\/a\/a\/w \/tmp\/sd\/v&/' >v120; sed -f v120 g; echo $status | sed 's/[0-9]+:/N:/'
      seq 1 120 | sed 's/.*/w \/tmp\/sd\/w&/' >w120; sed -f w120 g
      """
    Then it prints
      """
      abc

      abc

      sed: Too many files in w commands 1
      sed N: error
      sed: Too many files in w commands 2 
      nfiles = 120; MAXF = 120
      """

  @FOG_RC_RUN_291
  Scenario: comm prints the lines of two sorted files in three columns, leaving out those its flags name, its lines cut after 2047 bytes and compared as signed chars
    When rc runs the script
      """
      rm -rf /tmp/cm; mkdir /tmp/cm; cd /tmp/cm
      {echo a; echo b; echo d; echo f} >x; {echo b; echo c; echo d; echo g; echo h} >y
      comm x y
      comm -1 x y; comm -2 x y; comm -3 x y
      comm -12 x y; comm -13 x y; comm -23 x y; comm -123 x y
      comm -21 x y; comm -1 -1 x y; comm -2 -2 x y
      comm x x; comm /dev/null y; comm x /dev/null; comm /dev/null /dev/null
      cat y | comm - x
      echo -n tail >>x; comm x y
      comm; ~ $status 'comm '[0-9]*': usage' && echo usage status
      comm x; comm -4 x y
      comm x /nonesuch; ~ $status 'comm '[0-9]*': open' && echo open status
      comm /nonesuch y
      awk 'BEGIN { for (i = 0; i < 2100; i++) printf "a"; print "" }' >long; comm long long | awk '{ print length($0) }'
      awk 'BEGIN { for (i = 0; i < 2047; i++) printf "a"; print "bc" }' >long2; comm long2 /dev/null | awk '{ print length($0) }'
      echo é >u; echo e >v; comm u v; comm v u
      echo end
      """
    Then it prints
      """
      a
      		b
      	c
      		d
      f
      	g
      	h
      	b
      c
      	d
      g
      h
      a
      	b
      	d
      f
      a
      	c
      f
      	g
      	h
      b
      d
      c
      g
      h
      a
      f
      b
      d
      	b
      c
      	d
      g
      h
      a
      	b
      	d
      f
      		a
      		b
      		d
      		f
      	b
      	c
      	d
      	g
      	h
      a
      b
      d
      f
      	a
      		b
      c
      		d
      	f
      g
      h
      a
      		b
      	c
      		d
      f
      	g
      	h
      usage: comm [-123] file1 file2
      usage status
      usage: comm [-123] file1 file2
      usage: comm [-123] file1 file2
      comm: cannot open /nonesuch: file does not exist: '/nonesuch'
      open status
      comm: cannot open /nonesuch: file does not exist: '/nonesuch'
      2049
      54
      2047
      1
      é
      	e
      	é
      e
      end
      """

  @FOG_RC_RUN_292
  Scenario: strings prints each run of printable runes as long as its minimum, after its offset, and names each file of several
    When rc runs the script
      """
      mkdir /tmp/st; cd /tmp/st
      {echo -n short; echo -n x | tr x '\001'; echo -n 'longer string'; echo -n x | tr x '\177'; echo 'tab	tab'; echo 'héllo wörld'; echo -n 'ab'} >f
      echo 'hello world' >a
      strings f
      strings -m 3 f
      strings -m 20 f
      strings -m 1 f | sed 3q
      strings -m4 f a
      strings -m 0; ~ $status 'strings '[0-9]*': usage' && echo usage status
      strings -m; strings -x
      strings /nonesuch a
      cat f | strings
      echo -n 'abcdefgh' | strings
      echo end
      """
    Then it prints
      """
             6: longer string
            29: héllo wörld
             0: short
             6: longer string
            20: tab
            24: tab
            29: héllo wörld
             0: short
             6: longer string
            20: tab
      f:
             0: short
             6: longer string
            29: héllo wörld
      a:
             0: hello world
      usage: strings [-m min] [file...]
      usage status
      usage: strings [-m min] [file...]
      usage: strings [-m min] [file...]
      /nonesuch:
      open: file does not exist: '/nonesuch'
      a:
             0: hello world
             6: longer string
            29: héllo wörld
             0: abcdefgh
      end
      """

  @FOG_RC_RUN_293
  Scenario: du warns of a directory it cannot read and counts it as empty
    Given a file server holding "notes" with "hello", on descriptor 3, whose directory's reads fail with "no reading"
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      du -a /tmp/fs
      ~ $status '' && echo du status
      """
    Then it prints
      """
      du: /tmp/fs: no reading
      0	/tmp/fs
      du status
      """

  @FOG_RC_RUN_295
  Scenario: sort's numbers with exponents, its field options and their dump, its errors and statuses, and its merges of many temporary files
    When rc runs the script
      """
      mkdir /tmp/so; cd /tmp/so
      {echo 'b 2.5e1 x'; echo 'a -3E-1 y'; echo 'c 007 z'; echo 'd 1e+2 w'; echo 'e .5 v'; echo 'f -0 u'; echo 'g 1.5e1x t'; echo 'h 0.0e9 s'; echo 'i 1e1000 r'; echo 'j -.e5 q'} >n
      sort -n +1 n; sort -g +1 n; sort -rn +1 -2 n; sort -k2n n; sort -k2,2nr n; sort -k 2.2,2.4 n
      sort -v </dev/null; sort -v -b -f -r </dev/null; sort -v +1 -2 +3.4b -5.6 -k 2.3b,4.5 -c -u -o /tmp/so/vo -l 100 </dev/null
      sort -v +.2 -.3 </dev/null; sort -v -k 3 -k 1.1b,1.0 -k 2nr </dev/null; sort -v -T /tmp -tx -m -d -i -w </dev/null
      sort -x; ~ $status 'sort '[0-9]*': option' && echo option status
      sort +x; sort -k 0; sort -k 1.0; sort -k 1,2Q; sort -nM n; sort -k1 -n n | sed 1q
      sort -t '
      ' n
      ~ $status 'sort '[0-9]*': rob' && echo rob status
      sort +1 +2 +3 +4 +5 +6 +7 +8 +9 +10 +11 +12 +13 +14 +15 +16 +17 +18 +19 +20 +21 n
      x=`{awk 'BEGIN { for (i = 0; i < 40; i++) printf "./" }'}; sort -T /tmp/so/$x -l 1 n; ~ $status 'sort '[0-9]*': tdir' && echo tdir status
      x=`{awk 'BEGIN { for (i = 0; i < 39; i++) printf "./" }'}; sort -T /tmp/so/$x -l 2 n | sed 2q
      seq 1 300 | sort -l 10 -r | sed 3q; seq 1 300 | sort -l 10 -T /tmp/so -n | sed -n '1p;150p;300p'
      seq 1 25 | sort -l 2 -u -T/tmp/so | sed -n '1p;$p'; seq 1 120 | sed 's/^/x/' | sort -l 10 -ox2 -T /tmp/so; sed -n '1p;$p' x2
      sort -o n n; sed 2q n
      {echo Mar; echo jan; echo FEB; echo xyz; echo Dec} | sort -M; {echo Mar; echo jan; echo FEB} | sort -Mr
      {seq 1 5; echo 3} | sort -c; ~ $status 'sort '[0-9]*': order' && echo order status
      for(i in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16) echo prefixprefixprefix$i >>rad; sort rad | sed -n '1p;8p;16p'; sort -f rad | sed 1q; sort -r rad | sed 1q
      for(i in 1 2 3 4 5 6 7 8 9 10 11 12 13 14) echo samesame$i >>rad14; sort -r rad14 | sed 1q
      {echo 'a é b'; echo 'c é a'; echo 'b é c'} | sort -t é +1
      echo end
      """
    Then it prints
      """
      a -3E-1 y
      f -0 u
      h 0.0e9 s
      j -.e5 q
      e .5 v
      d 1e+2 w
      i 1e1000 r
      g 1.5e1x t
      b 2.5e1 x
      c 007 z
      a -3E-1 y
      f -0 u
      h 0.0e9 s
      j -.e5 q
      e .5 v
      c 007 z
      g 1.5e1x t
      b 2.5e1 x
      d 1e+2 w
      i 1e1000 r
      c 007 z
      b 2.5e1 x
      g 1.5e1x t
      d 1e+2 w
      i 1e1000 r
      e .5 v
      f -0 u
      h 0.0e9 s
      j -.e5 q
      a -3E-1 y
      a -3E-1 y
      f -0 u
      h 0.0e9 s
      j -.e5 q
      e .5 v
      d 1e+2 w
      i 1e1000 r
      g 1.5e1x t
      b 2.5e1 x
      c 007 z
      c 007 z
      b 2.5e1 x
      g 1.5e1x t
      d 1e+2 w
      i 1e1000 r
      e .5 v
      f -0 u
      h 0.0e9 s
      j -.e5 q
      a -3E-1 y
      j -.e5 q
      f -0 u
      a -3E-1 y
      e .5 v
      h 0.0e9 s
      c 007 z
      g 1.5e1x t
      d 1e+2 w
      i 1e1000 r
      b 2.5e1 x
      sort
      =========
      	 00 fe fd fc fb fa f9 f8 f7 f6 f5 f4 f3 f2 f1 f0
      	 ef ee ed ec eb ea e9 e8 e7 e6 e5 e4 e3 e2 e1 e0
      	 df de dd dc db da d9 d8 d7 d6 d5 d4 d3 d2 d1 d0
      	 cf ce cd cc cb ca c9 c8 c7 c6 c5 c4 c3 c2 c1 c0
      	 bf be bd bc bb ba b9 b8 b7 b6 b5 b4 b3 b2 b1 b0
      	 af ae ad ac ab aa a9 a8 a7 a6 a5 a4 a3 a2 a1 a0
      	 9f be bd bc bb ba b9 b8 b7 b6 b5 b4 b3 b2 b1 b0
      	 af ae ad ac ab aa a9 a8 a7 a6 a5 84 83 82 81 80
      	 80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f
      	 90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f
      	 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae af
      	 b0 b1 b2 b3 b4 b5 b6 b7 b8 b9 ba bb bc bd be bf
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f d7 4f 55 55 55 55 59 de df
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f f7 4f 55 55 55 55 59 fe ff
      sort -b -f -r
      =========
      sort +1.* -2.* +3.4b -5.6 +1.2b -3.5 -c -u -o /tmp/so/vo -l 100
      sort +*.2 -*.3
      =========
      sort +2.* -*.* +0.0b -1.0 +1.* -*.*nr
      =========
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 30 31 32 33 34 35 36 37 38 39 00 00 00 00 00 00
      	 00 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 00 00 00 00 00
      	 00 61 62 63 64 65 66 67 68 69 6a 6b 6c 6d 6e 6f
      	 70 71 72 73 74 75 76 77 78 79 7a 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      sort -d -i -w
      =========
      sort: unknown option: -x
      option status
      sort: unknown option: +x
      sort: field offset must be positive
      sort: character offset must be positive
      sort: unknown option: field.Q
      sort: illegal combination of flags: c0
      sort: global field set after -k
      b 2.5e1 x
      aw come on, rob
      rob status
      sort: too many fields specified
      temp file directory name is too long: /tmp/so/././././././././././././././././././././././././././././././././././././././././
      tdir status
      temp file directory name is too long: /tmp/so/./././././././././././././././././././././././././././././././././././././././
      99
      98
      97
      1
      150
      300
      1
      9
      x1
      x99
      a -3E-1 y
      b 2.5e1 x
      xyz
      jan
      FEB
      Mar
      Dec
      Mar
      FEB
      jan
      sort: -c file not in sort
      order status
      prefixprefixprefix1
      prefixprefixprefix16
      prefixprefixprefix9
      prefixprefixprefix1
      prefixprefixprefix9
      samesame9
      c é a
      a é b
      b é c
      end
      """

  @FOG_RC_RUN_296
  Scenario: sort's keys as -v shows their bytes, its option forms and the status each error leaves, its temporary files and how many it merges at once
    When rc runs the script
      """
      mkdir /tmp/sp; cd /tmp/sp
      fn st { ~ $status 'sort '[0-9]*': '$1 && echo $1 status }
      {echo 007; echo -0.0; echo .; echo 1e; echo 1e-; echo -e; echo 00.00; echo 1.50; echo 1.5; echo 1e12; echo 1e-12; echo -1e9; echo 12e3x; echo 0e0; echo -.5; echo 100} >nums
      sort -v -n nums >[2=1]; sort -v -g nums >[2=1]; sort -v -rn nums >[2=1]
      {echo 'aé~'; echo 'Ab'; echo 'a b'; echo '~x'; echo 'é'} >chars
      sort -v -f chars >[2=1]; sort -v -d chars >[2=1]; sort -v -i chars >[2=1]; sort -v -r chars >[2=1]; sort -v -w chars >[2=1]; sort -v -dfir chars >[2=1]
      sort -v -k 1b,1 -b chars >[2=1]; sort -v -k2.1,2.0 chars >[2=1]; sort -v -k,1 chars >[2=1] | sed 2q
      {echo a; echo ab; echo a} | sort -u; {echo a; echo ab; echo a} | sort -cu; st order
      sort +x; st option; sort -k 0; st option; sort -k 1.0; st option; sort -k 1,2Q; st option; sort -nM nums; st option; sort -k1 -n nums | sed 1q
      sort +1 +2 +3 +4 +5 +6 +7 +8 +9 +10 +11 +12 +13 +14 +15 +16 +17 +18 +19 +20 +21 nums; st option
      sort -o /nonesuch/x nums; st create; {sort -T /nonesuch -l 1 nums >[2=1]; st create} | sed 's/sort\.[0-9]+\./sort.N./'
      sort -ox1 -o nums; sed 1q x1; sort -o x2 nums -T; sed 1q x2; sort -Tx -T /tmp -l 2 nums | sed 1q
      sort -k; sort -v -k2 -k3,4 -k ,2 -1 -2 +1 -3 -.5 </dev/null; sort -l; sort -l5 nums | sed 1q; sort -t; sort -tx nums | sed 1q
      seq 1 100 | sort -l 10 -T /tmp/sp | sed -n '1p;100p'; seq 1 110 | sort -l 10 -T /tmp/sp | sed -n '1p;110p'; ls /tmp/sp | grep -c 'sort\.'
      for(i in 1 2 3 4 5 6 7) {echo X$i; echo x$i} >>f14; sort -f f14 | sed 3q; echo Xz >>f14; sort -f f14 | sed 3q; echo xz >>f14; sort -f f14 | sed 3q
      seq 1 5 >five; x=`{awk 'BEGIN { for (i = 0; i < 36; i++) printf "./" }'}; sort -T /tmp/sp/$x -l 1 five; st tdir; x=`{awk 'BEGIN { for (i = 0; i < 35; i++) printf "./" }'}; sort -T /tmp/sp/$x^. -l 1 five | sed 1q
      @{cat /dev/ppid; exec sort -T /nonesuch -l 1 five} >[2=1] | awk 'index($0, sprintf("sort.%04d.0000", $1 % 10000)) { print "named by pid" }'
      {echo a; echo a; echo ax; echo a; echo axx; echo b; echo axb} | tr x '\000' >nul; sort -u nul | xd -c | sed 1q; sort -f nul | xd -c | sed 1q; sort -d nul | xd -c | sed 1q; sort -r nul | xd -c | sed 1q
      sort -l 2 -u -T /tmp/sp nul | xd -c | sed 1q; {cat nul; cat nul; cat nul} | sort | xd -c | sed 2q; sort -c nul; st order
      for(i in 1 2 3 4 5 6 7) {echo a p$i; echo b q$i} >>tie14; sort -k1,1 tie14 | tr '\012' ' '; echo; echo a p8 >>tie14; sort -k1,1 tie14 | tr '\012' ' '; echo
      for(o in 'b a b a b a b a b a b a b a' 'b b a a b b a a b b a a b b' 'c a b c a b c a b c a b c a' 'b c c a b a c b a c a b b c') {
      	n=0; {for(k in `{echo $o}) { n=`{echo $n | awk '{ print $1 + 1 }'}; echo $k $n }} >tie; sort -k1,1 tie | tr '\012' ' '; echo
      }
      {echo 0.5; echo 0.05; echo 0.005; echo .50; echo -0.05; echo 5e-1} | sort -g; {echo 123; echo 129; echo 120} | sort -n -k1.1,1.2
      sort -é; sort -k1é nums; sort +1é nums
      sort -v -2 </dev/null; sort -v +1 -2 -3 </dev/null; sort -v +1 -k2 -3 </dev/null; sort -v -b +1 </dev/null; sort -v -ff +1 -0 </dev/null
      sort -v +12.34 -56.78 -k 91.92,93.94 -k 9.9 </dev/null; sort -c five five; st option; sort five >[1=]; st write
      x=`{awk 'BEGIN { for (i = 0; i < 36; i++) printf "./" }'}; sort -l 1 -T /tmp/sp/$x five -T /tmp | sed 1q; sort -l 1 -T /tmp/sp/$x five -T; st tdir
      sort -o x5 five -o; sed 1q x5; sort -T /tmp/sp/$x five -l | sed 1q; sort -T /tmp/sp/$x -l 1 five -l; st tdir
      sort -k1.1,1.2nr <<EOF9x
      123
      129
      120
      EOF9x
      mkdir /tmp/sp/m; seq 1 110 >hund
      @{p=`{cat /dev/ppid}; mkdir /tmp/sp/m/`{echo $p | awk '{ printf "sort.%04d.0011", $1 % 10000 }'}; exec sort -l 10 -T /tmp/sp/m hund} >[2=1] | sed 's/sort\.[0-9]+\.0011: .*/sort.N.0011/'
      rm -rf /tmp/sp/m; mkdir /tmp/sp/m; {@{p=`{cat /dev/ppid}; mkdir /tmp/sp/m/`{echo $p | awk '{ printf "sort.%04d.0011", $1 % 10000 }'}; exec sort -l 10 -T /tmp/sp/m hund} >/dev/null >[2]/dev/null; st create}
      {echo a; echo -n bxc} | tr x '\000' | sort | xd -c; seq 1 20000 | sort >[1=]; st write
      sort -v +1.2b -3.9 +1b -2n </dev/null; sort -v +1 -9 </dev/null; sort -t </dev/null && echo t ok
      {for(i in `{seq 1 13}) echo ab$i; echo axz; echo a} | tr z '\000' | sort | xd -c | sed 3q
      {for(i in `{seq 1 13}) echo ab$i; echo a; echo axz} | tr z '\000' | sort -r | xd -c | sed 3q
      {echo axb; echo aa; echo ab} | tr x '\000' | sort -d | xd -c
      sort -v +1.b </dev/null; sort -v -k1.b </dev/null; st option
      {for(i in `{seq 1 13}) echo b$i; echo azx; echo a} | tr z '\000' | sort | xd -c | sed 2q
      {for(i in `{seq 1 13}) echo ab$i; echo azx; echo a} | tr z '\000' | sort | xd -c | sed 2q
      echo end
      """
    Then it prints
      """
      sort -n
      007
       30 40 41 37 00
      -0.0
       20 00
      .
       20 00
      1e
       30 40 41 31 00
      1e-
       30 40 41 31 00
      -e
       20 00
      00.00
       20 00
      1.50
       30 40 41 31 35 00
      1.5
       30 40 41 31 35 00
      1e12
       30 40 41 31 00
      1e-12
       30 40 41 31 00
      -1e9
       10 bf be ce ff
      12e3x
       30 40 42 31 32 00
      0e0
       20 00
      -.5
       10 bf bf ca ff
      100
       30 40 43 31 00
      =========
      -1e9
      -.5
      -0.0
      .
      0e0
      -e
      00.00
      1e12
      1e-12
      1e
      1e-
      1.50
      1.5
      007
      12e3x
      100
      sort -g
      007
       30 40 41 37 00
      -0.0
       20 00
      .
       20 00
      1e
       30 40 41 31 00
      1e-
       30 40 41 31 00
      -e
       20 00
      00.00
       20 00
      1.50
       30 40 41 31 35 00
      1.5
       30 40 41 31 35 00
      1e12
       30 40 4d 31 00
      1e-12
       30 40 35 31 00
      -1e9
       10 bf b5 ce ff
      12e3x
       30 40 45 31 32 00
      0e0
       20 00
      -.5
       10 bf bf ca ff
      100
       30 40 43 31 00
      =========
      -1e9
      -.5
      -0.0
      .
      0e0
      -e
      00.00
      1e-12
      1e
      1e-
      1.50
      1.5
      007
      100
      12e3x
      1e12
      sort -n -r
      007
       10 bf be c8 ff
      -0.0
       20 00
      .
       20 00
      1e
       10 bf be ce ff
      1e-
       10 bf be ce ff
      -e
       20 00
      00.00
       20 00
      1.50
       10 bf be ce ca ff
      1.5
       10 bf be ce ca ff
      1e12
       10 bf be ce ff
      1e-12
       10 bf be ce ff
      -1e9
       30 40 41 31 00
      12e3x
       10 bf bd ce cd ff
      0e0
       20 00
      -.5
       30 40 40 35 00
      100
       10 bf bc ce ff
      =========
      100
      12e3x
      007
      1.50
      1.5
      1e12
      1e-12
      1e
      1e-
      -0.0
      .
      -e
      00.00
      0e0
      -.5
      -1e9
      	 00 01 02 03 04 05 06 07 08 09 0a 0b 0c 0d 0e 0f
      	 10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f
      	 20 21 22 23 24 25 26 27 28 29 2a 2b 2c 2d 2e 2f
      	 30 31 32 33 34 35 36 37 38 39 3a 3b 3c 3d 3e 3f
      	 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 5b 5c 5d 5e 5f
      	 60 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 7b 7c 7d 7e 7f
      	 80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f
      	 90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f
      	 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae af
      	 b0 b1 b2 b3 b4 b5 b6 b7 b8 b9 ba bb bc bd be bf
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f d7 4f 55 55 55 55 59 de df
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f f7 4f 55 55 55 55 59 fe ff
      sort -f
      aé~
       41 45 7e 00
      Ab
       41 42 00
      a b
       41 20 42 00
      ~x
       7e 58 00
      é
       45 00
      =========
      a b
      Ab
      aé~
      é
      ~x
      	 00 00 00 00 00 00 00 00 00 09 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 20 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 30 31 32 33 34 35 36 37 38 39 00 00 00 00 00 00
      	 00 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 00 00 00 00 00
      	 00 61 62 63 64 65 66 67 68 69 6a 6b 6c 6d 6e 6f
      	 70 71 72 73 74 75 76 77 78 79 7a 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 c0 c1 c2 c3 c4 c5 c6 c7 c8 c9 ca cb cc cd ce cf
      	 d0 d1 d2 d3 d4 d5 d6 00 d8 d9 da db dc dd 00 00
      	 e0 e1 e2 e3 e4 e5 e6 e7 e8 e9 ea eb ec ed ee ef
      	 f0 f1 f2 f3 f4 f5 f6 00 f8 f9 fa fb fc fd 00 00
      sort -d
      aé~
       61 c3 a9 00
      Ab
       41 62 00
      a b
       61 20 62 00
      ~x
       78 00
      é
       c3 a9 00
      =========
      Ab
      a b
      aé~
      ~x
      é
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 20 21 22 23 24 25 26 27 28 29 2a 2b 2c 2d 2e 2f
      	 30 31 32 33 34 35 36 37 38 39 3a 3b 3c 3d 3e 3f
      	 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 5b 5c 5d 5e 5f
      	 60 61 62 63 64 65 66 67 68 69 6a 6b 6c 6d 6e 6f
      	 70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      sort -i
      aé~
       61 7e 00
      Ab
       41 62 00
      a b
       61 20 62 00
      ~x
       7e 78 00
      é
       00
      =========
      é
      Ab
      a b
      aé~
      ~x
      sort -r
      aé~
       9e 3c 56 81 ff
      Ab
       be 9d ff
      a b
       9e df 9d ff
      ~x
       81 87 ff
      é
       3c 56 ff
      =========
      é
      ~x
      aé~
      a b
      Ab
      	 00 01 02 03 04 05 06 07 08 00 0a 0b 0c 0d 0e 0f
      	 10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f
      	 00 21 22 23 24 25 26 27 28 29 2a 2b 2c 2d 2e 2f
      	 30 31 32 33 34 35 36 37 38 39 3a 3b 3c 3d 3e 3f
      	 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 5b 5c 5d 5e 5f
      	 60 61 62 63 64 65 66 67 68 69 6a 6b 6c 6d 6e 6f
      	 70 71 72 73 74 75 76 77 78 79 7a 7b 7c 7d 7e 7f
      	 80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f
      	 90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f
      	 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae af
      	 b0 b1 b2 b3 b4 b5 b6 b7 b8 b9 ba bb bc bd be bf
      	 c0 c1 c2 c3 c4 c5 c6 c7 c8 c9 ca cb cc cd ce cf
      	 d0 d1 d2 d3 d4 d5 d6 d7 d8 d9 da db dc dd de df
      	 e0 e1 e2 e3 e4 e5 e6 e7 e8 e9 ea eb ec ed ee ef
      	 f0 f1 f2 f3 f4 f5 f6 f7 f8 f9 fa fb fc fd fe ff
      sort -w
      aé~
       61 c3 a9 7e 00
      Ab
       41 62 00
      a b
       61 62 00
      ~x
       7e 78 00
      é
       c3 a9 00
      =========
      Ab
      a b
      aé~
      ~x
      é
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 df 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 cf ce cd cc cb ca c9 c8 c7 c6 00 00 00 00 00 00
      	 00 be bd bc bb ba b9 b8 b7 b6 b5 b4 b3 b2 b1 b0
      	 af ae ad ac ab aa a9 a8 a7 a6 a5 00 00 00 00 00
      	 00 be bd bc bb ba b9 b8 b7 b6 b5 b4 b3 b2 b1 b0
      	 af ae ad ac ab aa a9 a8 a7 a6 a5 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      	 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00
      sort -d -f -i -r
      aé~
       be ff
      Ab
       be bd ff
      a b
       be df bd ff
      ~x
       a7 ff
      é
       ff
      =========
      ~x
      Ab
      a b
      aé~
      é
      sort: global field set after -k
      sort -b +0.*b -1.*
      aé~
       61 c3 a9 7e 00
       61 c3 a9 7e 00
      Ab
       41 62 00
       41 62 00
      a b
       61 00
       61 20 62 00
      ~x
       7e 78 00
       7e 78 00
      é
       c3 a9 00
       c3 a9 00
      =========
      Ab
      a b
      aé~
      ~x
      é
      sort +1.0 -2.0
      aé~
       00
       61 c3 a9 7e 00
      Ab
       00
       41 62 00
      a b
       20 62 00
       61 20 62 00
      ~x
       00
       7e 78 00
      é
       00
       c3 a9 00
      =========
      Ab
      aé~
      ~x
      é
      a b
      sort +*.* -1.*
      aé~
      a
      ab
      sort: -c file not in sort
      order status
      sort: unknown option: +x
      option status
      sort: field offset must be positive
      option status
      sort: character offset must be positive
      option status
      sort: unknown option: field.Q
      option status
      sort: illegal combination of flags: c0
      option status
      sort: global field set after -k
      -1e9
      sort: too many fields specified
      option status
      sort: create /nonesuch/x: file does not exist: '/nonesuch'
      create status
      sort: create /nonesuch/sort.N.0000: file does not exist: '/nonesuch'
      create status
      sed: Can't open x1
      sort +1.* -*.* +2.* -4.* +*.* -2.* +*.* -1.* +*.* -2.* +1.* -3.* +*.* -*.5
      =========
      1
      99
      1
      99
      0
      X1
      x1
      X2
      X1
      x1
      X2
      X1
      x1
      X2
      temp file directory name is too long: /tmp/sp/././././././././././././././././././././././././././././././././././././
      tdir status
      1
      named by pid
      0000000   a \n  b \n
      0000000   a \n  a \n  a 00 \n  a \n  a 00 00 \n  a 00  b
      0000000   a \n  a \n  a 00 \n  a \n  a 00 00 \n  a 00  b
      0000000   b \n  a \n  a \n  a 00 \n  a \n  a 00  b \n  a
      0000000   a \n  b \n
      0000000   a \n  a \n  a \n  a \n  a \n  a \n  a \n  a \n
      0000010   a \n  a 00 \n  a 00 \n  a 00 00 \n  a 00 00 \n
      sort: -c file not in sort
      order status
      a p1 a p2 a p3 a p4 a p5 a p6 a p7 b q1 b q2 b q3 b q4 b q5 b q6 b q7 
      a p1 a p2 a p3 a p4 a p5 a p6 a p7 a p8 b q1 b q2 b q3 b q4 b q5 b q6 b q7 
      a 10 a 12 a 14 a 2 a 4 a 6 a 8 b 1 b 11 b 13 b 3 b 5 b 7 b 9 
      a 11 a 12 a 3 a 4 a 7 a 8 b 1 b 10 b 13 b 14 b 2 b 5 b 6 b 9 
      a 11 a 14 a 2 a 5 a 8 b 12 b 3 b 6 b 9 c 1 c 10 c 13 c 4 c 7 
      a 11 a 4 a 6 a 9 b 1 b 12 b 13 b 5 b 8 c 10 c 14 c 2 c 3 c 7 
      -0.05
      0.005
      0.05
      0.5
      .50
      5e-1
      120
      123
      129
      sort: unknown option: -�
      sort: unknown option: field.�
      sort: unknown option: field.�
      sort +*.* -2.*
      =========
      sort +1.* -2.* +*.* -3.*
      =========
      sort +1.* -*.* +1.* -*.* +*.* -3.*
      =========
      sort -b +1.*b -*.*b
      =========
      	 00 01 02 03 04 05 06 07 08 09 0a 0b 0c 0d 0e 0f
      	 10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f
      	 20 21 22 23 24 25 26 27 28 29 2a 2b 2c 2d 2e 2f
      	 30 31 32 33 34 35 36 37 38 39 3a 3b 3c 3d 3e 3f
      	 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 5b 5c 5d 5e 5f
      	 60 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 7b 7c 7d 7e 7f
      	 80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f
      	 90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f
      	 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae af
      	 b0 b1 b2 b3 b4 b5 b6 b7 b8 b9 ba bb bc bd be bf
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f d7 4f 55 55 55 55 59 de df
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f f7 4f 55 55 55 55 59 fe ff
      	 00 01 02 03 04 05 06 07 08 09 0a 0b 0c 0d 0e 0f
      	 10 11 12 13 14 15 16 17 18 19 1a 1b 1c 1d 1e 1f
      	 20 21 22 23 24 25 26 27 28 29 2a 2b 2c 2d 2e 2f
      	 30 31 32 33 34 35 36 37 38 39 3a 3b 3c 3d 3e 3f
      	 40 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 5b 5c 5d 5e 5f
      	 60 41 42 43 44 45 46 47 48 49 4a 4b 4c 4d 4e 4f
      	 50 51 52 53 54 55 56 57 58 59 5a 7b 7c 7d 7e 7f
      	 80 81 82 83 84 85 86 87 88 89 8a 8b 8c 8d 8e 8f
      	 90 91 92 93 94 95 96 97 98 99 9a 9b 9c 9d 9e 9f
      	 a0 a1 a2 a3 a4 a5 a6 a7 a8 a9 aa ab ac ad ae af
      	 b0 b1 b2 b3 b4 b5 b6 b7 b8 b9 ba bb bc bd be bf
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f d7 4f 55 55 55 55 59 de df
      	 41 41 41 41 41 41 41 43 45 45 45 45 49 49 49 49
      	 44 4e 4f 4f 4f 4f 4f f7 4f 55 55 55 55 59 fe ff
      sort -f +1.* -0.*f
      =========
      sort +12.34 -56.78 +90.91 -92.94 +8.8 -*.*
      =========
      sort: -c can have at most one input file
      option status
      1
      temp file directory name is too long: /tmp/sp/././././././././././././././././././././././././././././././././././././
      tdir status
      1
      1
      temp file directory name is too long: /tmp/sp/././././././././././././././././././././././././././././././././././././
      tdir status
      120
      123
      129
      sort: create /tmp/sp/m/sort.N.0011
      create status
      sort: newline added
      0000000   a \n  b 00  c \n
      0000006 
      write status
      sort +1.2b -3.9 +1.*b -2.*n
      =========
      sort +1.* -9.*
      =========
      t ok
      0000000   a \n  a  b  1 \n  a  b  1  0 \n  a  b  1  1 \n
      0000010   a  b  1  2 \n  a  b  1  3 \n  a  b  2 \n  a  b
      0000020   3 \n  a  b  4 \n  a  b  5 \n  a  b  6 \n  a  b
      0000000   a  x 00 \n  a  b  9 \n  a  b  8 \n  a  b  7 \n
      0000010   a  b  6 \n  a  b  5 \n  a  b  4 \n  a  b  3 \n
      0000020   a  b  2 \n  a  b  1  3 \n  a  b  1  2 \n  a  b
      0000000   a  a \n  a 00  b \n  a  b \n
      000000a 
      sort +1.*b -*.*
      =========
      sort +0.*b -*.*
      =========
      0000000   a 00  x \n  a \n  b  1 \n  b  1  0 \n  b  1  1
      0000010  \n  b  1  2 \n  b  1  3 \n  b  2 \n  b  3 \n  b
      0000000   a 00  x \n  a \n  a  b  1 \n  a  b  1  0 \n  a
      0000010   b  1  1 \n  a  b  1  2 \n  a  b  1  3 \n  a  b
      end
      """

  @FOG_RC_RUN_297
  Scenario: diff finds the same changes as 9front's between pseudo-random files whose lines repeat and collide in its hash
    When rc runs the script
      """
      mkdir /tmp/dr; cd /tmp/dr
      fn gen { awk -v 's='$1 'BEGIN { srand(s); split("aae baa aaf bab c d", w, " "); n = int(rand()*25); for (j = 0; j < n; j++) print w[int(rand()*6)+1] }' }
      for(i in `{seq 1 30}) {
      	gen $i >a; gen 9$i >b
      	echo '#' $i; diff a b; diff -e a b; diff -u a b | sed 1,2d; diff -c a b | sed 1,3d
      }
      fn gen2 { awk -v 's='$1 -v 'set='$2 'BEGIN { srand(s); n = split(set, w, ","); m = int(rand()*20); for (j = 0; j < m; j++) print w[int(rand()*n)+1] }' }
      for(i in `{seq 1 25}) {
      	gen2 $i 'aae,baa,c,x1,a b,a  b' >a; gen2 7$i 'baa,aaf,c,y1, a b,a	b,ab' >b
      	echo '#' $i; diff a b; diff -b a b; diff -w a b; diff -n a b; diff -f a b
      	cat a b >ab; diff a ab; diff ab a | sed 3q
      }
      diff /dev/null /dev/null && echo empty alike; echo x >one; diff one one && echo one alike
      seq 1 600 >p; {cat p; echo axc | tr x '\000'; echo tail} >z1; {cat p; echo ayc; echo tail} >z2; diff z1 z2
      {cat p; awk 'BEGIN { for (i = 0; i < 5000; i++) printf "a"; print "xb" }' | tr x '\000'; echo next} >l1
      {cat p; awk 'BEGIN { for (i = 0; i < 5000; i++) printf "a"; print "c" }'; echo next} >l2; diff l1 l2 && echo long lines alike
      {cat p; awk 'BEGIN { for (i = 0; i < 4094; i++) printf "a"; print "xb" }' | tr x '\000'; echo next} >m1
      {cat p; awk 'BEGIN { for (i = 0; i < 4094; i++) printf "a"; print "xc" }' | tr x '\000'; echo next} >m2; diff m1 m2 && echo cut at a NUL alike
      echo aae >s1; echo baa >s2; diff s1 s2; diff -e s1 s2
      seq 1 30 >g1; for(n in 11 12 13) { sed 's/^5$/x/; s/^'$n'$/y/' g1 >g2; diff -u g1 g2 | sed 1,2d; diff -c g1 g2 | sed 1,3d }
      fn pair { awk -v 'x='$2 -v 'y='$3 'BEGIN { print x; print y }' >h1; awk -v 'y='$3 'BEGIN { print y }' >h2; diff $1 h1 h2; diff $1 h2 h1; echo '|' }
      pair -b 'c  b' 'b  f\t'; pair -b '\tbfe\t' '  cbe'; pair -b '\t' '\tacb e'; pair -n 'bübüzzbÿ' 'übü'; pair -b '\tü  abÿ\t' 'zzaéÿ'; pair -b 'ee afb d' 'eeafbd'; pair -b 'c   ba ' 'c ba '
      {echo ' lead'; echo x} >lb1; {echo ' lead'; echo y} >lb2; diff -b lb1 lb2
      mkdir dd; echo x >dd/-; diff - one dd <[0=]; diff - one dd >[0]/tmp/dr/wo >[2=1] | sed 's/diff1[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]:/diff1N:/'
      mkdir -p é/ddddd/sub e2/sub; x=`{awk 'BEGIN { for (i = 0; i < 502; i++) printf "./" }'}; diff -r /tmp/dr//$x^é/ddddd e2 >[2=1] | wc -c
      mkdir -p é/dddddddddd/sub e2/sub; x=`{awk 'BEGIN { for (i = 0; i < 502; i++) printf "./" }'}; diff -r /tmp/dr//$x^é/dddddddddd e2 >[2=1] | wc -c
      echo end
      """
    Then it prints
      """
      # 1
      1,5d0
      < d
      < aaf
      < baa
      < d
      < bab
      7,10c2
      < bab
      < bab
      < aae
      < aae
      ---
      > baa
      12,18d3
      < aaf
      < aaf
      < d
      < aae
      < d
      < aae
      < d
      12,18d
      7,10c
      baa
      .
      1,5d
      @@ -1,18 +1,3 @@
      -d
      -aaf
      -baa
      -d
      -bab
       c
      -bab
      -bab
      -aae
      -aae
      +baa
       c
      -aaf
      -aaf
      -d
      -aae
      -d
      -aae
      -d
      - baa
      - d
      - bab
        c
      - bab
      - bab
      - aae
      - aae
      + baa
        c
      - aaf
      - aaf
      - d
      - aae
      - d
      - aae
      - d
      # 2
      0a1
      > bab
      2a4
      > baa
      4,5c6
      < d
      < baa
      ---
      > aae
      7c8,10
      < baa
      ---
      > aaf
      > aae
      > aaf
      8a12
      > d
      9a14,16
      > bab
      > d
      > d
      10a18
      > c
      12a21,22
      > baa
      > aae
      12a
      baa
      aae
      .
      10a
      c
      .
      9a
      bab
      d
      d
      .
      8a
      d
      .
      7c
      aaf
      aae
      aaf
      .
      4,5c
      aae
      .
      2a
      baa
      .
      0a
      bab
      .
      @@ -1,12 +1,22 @@
      +bab
       c
       d
      +baa
       aaf
      -d
      -baa
      +aae
       bab
      -baa
      +aaf
      +aae
      +aaf
       baa
      +d
       aae
      +bab
      +d
      +d
       aae
      +c
       aaf
       d
      +baa
      +aae
        d
      + baa
        aaf
      - d
      - baa
      + aae
        bab
      - baa
      + aaf
      + aae
      + aaf
        baa
      + d
        aae
      + bab
      + d
      + d
        aae
      + c
        aaf
        d
      + baa
      + aae
      # 3
      1,2c1,5
      < bab
      < aaf
      ---
      > aaf
      > baa
      > baa
      > baa
      > aae
      3a7
      > baa
      5d8
      < d
      6a10,16
      > aaf
      > d
      > aaf
      > aaf
      > aaf
      > d
      > d
      6a
      aaf
      d
      aaf
      aaf
      aaf
      d
      d
      .
      5d
      3a
      baa
      .
      1,2c
      aaf
      baa
      baa
      baa
      aae
      .
      @@ -1,6 +1,16 @@
      -bab
      -aaf
      +aaf
      +baa
      +baa
      +baa
      +aae
       c
      +baa
       d
      -d
       baa
      +aaf
      +d
      +aaf
      +aaf
      +aaf
      +d
      +d
      + aaf
      + baa
      + baa
      + baa
      + aae
        c
      + baa
        d
      - d
        baa
      + aaf
      + d
      + aaf
      + aaf
      + aaf
      + d
      + d
      # 4
      1,11c1
      < bab
      < d
      < d
      < d
      < bab
      < aae
      < bab
      < aaf
      < baa
      < aae
      < d
      ---
      > aaf
      13,14d2
      < d
      < d
      16,17c4
      < d
      < aae
      ---
      > baa
      19,21c6
      < aae
      < baa
      < aaf
      ---
      > bab
      23,24c8,10
      < aae
      < d
      ---
      > bab
      > baa
      > aaf
      23,24c
      bab
      baa
      aaf
      .
      19,21c
      bab
      .
      16,17c
      baa
      .
      13,14d
      1,11c
      aaf
      .
      @@ -1,24 +1,10 @@
      -bab
      -d
      -d
      -d
      -bab
      -aae
      -bab
      -aaf
      -baa
      -aae
      -d
      +aaf
       c
      -d
      -d
       aaf
      -d
      -aae
      +baa
       c
      -aae
      -baa
      -aaf
      +bab
       c
      -aae
      -d
      +bab
      +baa
      +aaf
      - d
      - d
      - bab
      - aae
      - bab
      - aaf
      - baa
      - aae
      - d
      + aaf
        c
      - d
      - d
        aaf
      - d
      - aae
      + baa
        c
      - aae
      - baa
      - aaf
      + bab
        c
      - aae
      - d
      + bab
      + baa
      + aaf
      # 5
      1,2d0
      < aaf
      < aaf
      4,17c2
      < d
      < baa
      < c
      < baa
      < d
      < baa
      < aae
      < bab
      < aae
      < aaf
      < c
      < aaf
      < d
      < aae
      ---
      > baa
      4,17c
      baa
      .
      1,2d
      @@ -1,18 +1,3 @@
      -aaf
      -aaf
       baa
      -d
      -baa
      -c
      -baa
      -d
      -baa
      -aae
      -bab
      -aae
      -aaf
      -c
      -aaf
      -d
      -aae
      +baa
       c
        baa
      - d
      - baa
      - c
      - baa
      - d
      - baa
      - aae
      - bab
      - aae
      - aaf
      - c
      - aaf
      - d
      - aae
      + baa
        c
      # 6
      1c1,2
      < baa
      ---
      > aae
      > c
      2a4,9
      > baa
      > aae
      > aae
      > aae
      > c
      > baa
      3a11,12
      > aae
      > c
      4a14,15
      > aaf
      > baa
      5a17
      > aae
      7d18
      < c
      9d19
      < aaf
      11d20
      < baa
      12a22
      > d
      12a
      d
      .
      11d
      9d
      7d
      5a
      aae
      .
      4a
      aaf
      baa
      .
      3a
      aae
      c
      .
      2a
      baa
      aae
      aae
      aae
      c
      baa
      .
      1c
      aae
      c
      .
      @@ -1,12 +1,22 @@
      -baa
      +aae
      +c
       d
      +baa
      +aae
      +aae
      +aae
      +c
      +baa
       aaf
      +aae
      +c
       d
      +aaf
      +baa
       d
      +aae
       bab
      -c
       bab
      -aaf
       aae
      -baa
       bab
      +d
      + c
        d
      + baa
      + aae
      + aae
      + aae
      + c
      + baa
        aaf
      + aae
      + c
        d
      + aaf
      + baa
        d
      + aae
        bab
      - c
        bab
      - aaf
        aae
      - baa
        bab
      + d
      # 7
      1,2c1,4
      < baa
      < aaf
      ---
      > aae
      > aae
      > baa
      > baa
      5c7,11
      < bab
      ---
      > c
      > aaf
      > aaf
      > aaf
      > c
      6a13,16
      > aaf
      > baa
      > baa
      > c
      6a
      aaf
      baa
      baa
      c
      .
      5c
      c
      aaf
      aaf
      aaf
      c
      .
      1,2c
      aae
      aae
      baa
      baa
      .
      @@ -1,6 +1,16 @@
      -baa
      -aaf
      +aae
      +aae
      +baa
      +baa
       c
       d
      -bab
      +c
      +aaf
      +aaf
      +aaf
      +c
       baa
      +aaf
      +baa
      +baa
      +c
      + aae
      + aae
      + baa
      + baa
        c
        d
      - bab
      + c
      + aaf
      + aaf
      + aaf
      + c
        baa
      + aaf
      + baa
      + baa
      + c
      # 8
      1d0
      < aae
      3,8d1
      < d
      < d
      < baa
      < aae
      < aae
      < c
      10,11d2
      < aae
      < c
      13,16d3
      < d
      < c
      < c
      < c
      18,24c5,9
      < bab
      < baa
      < aaf
      < c
      < bab
      < baa
      < c
      ---
      > aaf
      > bab
      > aaf
      > d
      > aaf
      18,24c
      aaf
      bab
      aaf
      d
      aaf
      .
      13,16d
      10,11d
      3,8d
      1d
      @@ -1,24 +1,9 @@
      -aae
       d
      -d
      -d
      -baa
      -aae
      -aae
      -c
       bab
      -aae
      -c
       aaf
      -d
      -c
      -c
      -c
       baa
      -bab
      -baa
      -aaf
      -c
      -bab
      -baa
      -c
      +aaf
      +bab
      +aaf
      +d
      +aaf
      - d
      - d
      - baa
      - aae
      - aae
      - c
        bab
      - aae
      - c
        aaf
      - d
      - c
      - c
      - c
        baa
      - bab
      - baa
      - aaf
      - c
      - bab
      - baa
      - c
      + aaf
      + bab
      + aaf
      + d
      + aaf
      # 9
      1,4d0
      < d
      < aaf
      < baa
      < d
      6,11c2
      < d
      < c
      < baa
      < bab
      < aae
      < aaf
      ---
      > aae
      13,18d3
      < aaf
      < bab
      < c
      < c
      < baa
      < bab
      13,18d
      6,11c
      aae
      .
      1,4d
      @@ -1,18 +1,3 @@
      -d
      -aaf
      -baa
      -d
       c
      -d
      -c
      -baa
      -bab
      -aae
      -aaf
      +aae
       c
      -aaf
      -bab
      -c
      -c
      -baa
      -bab
      - baa
      - d
        c
      - d
      - c
      - baa
      - bab
      - aae
      - aaf
      + aae
        c
      - aaf
      - bab
      - c
      - c
      - baa
      - bab
      # 10
      1,2c1
      < d
      < d
      ---
      > aae
      4c3
      < c
      ---
      > aae
      6,7c5
      < bab
      < aaf
      ---
      > aae
      9d6
      < bab
      11a9,12
      > c
      > aaf
      > aae
      > c
      11a
      c
      aaf
      aae
      c
      .
      9d
      6,7c
      aae
      .
      4c
      aae
      .
      1,2c
      aae
      .
      @@ -1,12 +1,13 @@
      -d
      -d
      +aae
       aaf
      -c
      +aae
       aaf
      -bab
      -aaf
      +aae
       d
      -bab
       aae
       aae
      +c
      +aaf
      +aae
      +c
       baa
      + aae
        aaf
      - c
      + aae
        aaf
      - bab
      - aaf
      + aae
        d
      - bab
        aae
        aae
      + c
      + aaf
      + aae
      + c
        baa
      # 11
      1c1,3
      < c
      ---
      > aae
      > d
      > baa
      5c7
      < aae
      ---
      > c
      5c
      c
      .
      1c
      aae
      d
      baa
      .
      @@ -1,5 +1,7 @@
      -c
      +aae
      +d
      +baa
       aaf
       c
       c
      -aae
      +c
      + d
      + baa
        aaf
        c
        c
      - aae
      + c
      # 12
      1d0
      < bab
      3,24d1
      < d
      < c
      < c
      < aae
      < bab
      < aae
      < c
      < baa
      < bab
      < aae
      < d
      < bab
      < aae
      < c
      < baa
      < aaf
      < baa
      < bab
      < baa
      < aaf
      < baa
      < c
      3,24d
      1d
      @@ -1,24 +1,1 @@
      -bab
       d
      -d
      -c
      -c
      -aae
      -bab
      -aae
      -c
      -baa
      -bab
      -aae
      -d
      -bab
      -aae
      -c
      -baa
      -aaf
      -baa
      -bab
      -baa
      -aaf
      -baa
      -c
      - d
      - c
      - c
      - aae
      - bab
      - aae
      - c
      - baa
      - bab
      - aae
      - d
      - bab
      - aae
      - c
      - baa
      - aaf
      - baa
      - bab
      - baa
      - aaf
      - baa
      - c
      # 13
      1,2c1,5
      < bab
      < baa
      ---
      > c
      > d
      > c
      > aaf
      > aae
      4,7c7
      < c
      < aaf
      < d
      < baa
      ---
      > aae
      9a10
      > bab
      11c12
      < baa
      ---
      > aae
      13a15
      > c
      15c17
      < aae
      ---
      > baa
      17,18c19
      < baa
      < aaf
      ---
      > aae
      17,18c
      aae
      .
      15c
      baa
      .
      13a
      c
      .
      11c
      aae
      .
      9a
      bab
      .
      4,7c
      aae
      .
      1,2c
      c
      d
      c
      aaf
      aae
      .
      @@ -1,18 +1,19 @@
      -bab
      -baa
      +c
      +d
      +c
      +aaf
      +aae
       baa
      -c
      -aaf
      -d
      -baa
      +aae
       c
       d
      +bab
       baa
      -baa
      +aae
       bab
       aaf
      +c
       bab
      -aae
      +baa
       c
      -baa
      -aaf
      +aae
      + c
      + d
      + c
      + aaf
      + aae
        baa
      - c
      - aaf
      - d
      - baa
      + aae
        c
        d
      + bab
        baa
      - baa
      + aae
        bab
        aaf
      + c
        bab
      - aae
      + baa
        c
      - baa
      - aaf
      + aae
      # 14
      1,2c1
      < aaf
      < c
      ---
      > bab
      4d2
      < c
      6c4,5
      < bab
      ---
      > aaf
      > c
      8c7,10
      < baa
      ---
      > c
      > aaf
      > aae
      > bab
      10,12c12,13
      < baa
      < d
      < d
      ---
      > aaf
      > aae
      10,12c
      aaf
      aae
      .
      8c
      c
      aaf
      aae
      bab
      .
      6c
      aaf
      c
      .
      4d
      1,2c
      bab
      .
      @@ -1,12 +1,13 @@
      -aaf
      -c
      +bab
       aaf
      -c
       aae
      -bab
      +aaf
      +c
       d
      -baa
      +c
      +aaf
      +aae
      +bab
       d
      -baa
      -d
      -d
      +aaf
      +aae
      + bab
        aaf
      - c
        aae
      - bab
      + aaf
      + c
        d
      - baa
      + c
      + aaf
      + aae
      + bab
        d
      - baa
      - d
      - d
      + aaf
      + aae
      # 15
      0a1,2
      > bab
      > c
      2c4,5
      < baa
      ---
      > aaf
      > aaf
      4,5c7
      < c
      < c
      ---
      > baa
      4,5c
      baa
      .
      2c
      aaf
      aaf
      .
      0a
      bab
      c
      .
      @@ -1,5 +1,7 @@
      +bab
      +c
       baa
      -baa
      +aaf
      +aaf
       c
      -c
      -c
      +baa
        baa
      - baa
      + aaf
      + aaf
        c
      - c
      - c
      + baa
      # 16
      1,24d0
      < baa
      < c
      < d
      < c
      < aaf
      < baa
      < baa
      < aaf
      < aae
      < baa
      < aaf
      < c
      < c
      < aaf
      < aaf
      < bab
      < aaf
      < baa
      < aaf
      < d
      < bab
      < baa
      < aaf
      < bab
      1,24d
      @@ -1,24 +1,0 @@
      -baa
      -c
      -d
      -c
      -aaf
      -baa
      -baa
      -aaf
      -aae
      -baa
      -aaf
      -c
      -c
      -aaf
      -aaf
      -bab
      -aaf
      -baa
      -aaf
      -d
      -bab
      -baa
      -aaf
      -bab
      - d
      - c
      - aaf
      - baa
      - baa
      - aaf
      - aae
      - baa
      - aaf
      - c
      - c
      - aaf
      - aaf
      - bab
      - aaf
      - baa
      - aaf
      - d
      - bab
      - baa
      - aaf
      - bab
      # 17
      1,3c1
      < aae
      < baa
      < baa
      ---
      > baa
      5,6d2
      < d
      < d
      8,9c4,7
      < aae
      < aae
      ---
      > baa
      > c
      > baa
      > bab
      11,12c9,13
      < aae
      < baa
      ---
      > baa
      > bab
      > aae
      > c
      > bab
      13a15
      > aae
      15,17c17,18
      < aaf
      < bab
      < aaf
      ---
      > baa
      > bab
      15,17c
      baa
      bab
      .
      13a
      aae
      .
      11,12c
      baa
      bab
      aae
      c
      bab
      .
      8,9c
      baa
      c
      baa
      bab
      .
      5,6d
      1,3c
      baa
      .
      @@ -1,18 +1,19 @@
      -aae
      -baa
      -baa
      +baa
       c
      -d
      -d
       c
      -aae
      -aae
      +baa
      +c
      +baa
      +bab
       baa
      -aae
      -baa
      +baa
      +bab
      +aae
      +c
      +bab
       baa
      +aae
       aaf
      -aaf
      -bab
      -aaf
      +baa
      +bab
       baa
      - baa
      + baa
        c
      - d
      - d
        c
      - aae
      - aae
      + baa
      + c
      + baa
      + bab
        baa
      - aae
      - baa
      + baa
      + bab
      + aae
      + c
      + bab
        baa
      + aae
        aaf
      - aaf
      - bab
      - aaf
      + baa
      + bab
        baa
      # 18
      1c1,7
      < d
      ---
      > baa
      > baa
      > aae
      > baa
      > baa
      > aae
      > baa
      3c9,10
      < aaf
      ---
      > baa
      > bab
      5,12c12,13
      < bab
      < c
      < aaf
      < bab
      < baa
      < baa
      < c
      < bab
      ---
      > aae
      > aae
      5,12c
      aae
      aae
      .
      3c
      baa
      bab
      .
      1c
      baa
      baa
      aae
      baa
      baa
      aae
      baa
      .
      @@ -1,12 +1,13 @@
      -d
      +baa
      +baa
      +aae
      +baa
      +baa
      +aae
      +baa
       c
      -aaf
      +baa
      +bab
       c
      -bab
      -c
      -aaf
      -bab
      -baa
      -baa
      -c
      -bab
      +aae
      +aae
      + baa
      + aae
      + baa
      + baa
      + aae
      + baa
        c
      - aaf
      + baa
      + bab
        c
      - bab
      - c
      - aaf
      - bab
      - baa
      - baa
      - c
      - bab
      + aae
      + aae
      # 19
      1,2c1
      < d
      < baa
      ---
      > aae
      4d2
      < bab
      5a4,7
      > baa
      > d
      > c
      > d
      5a
      baa
      d
      c
      d
      .
      4d
      1,2c
      aae
      .
      @@ -1,5 +1,7 @@
      -d
      -baa
      +aae
       c
      -bab
       baa
      +baa
      +d
      +c
      +d
      + aae
        c
      - bab
        baa
      + baa
      + d
      + c
      + d
      # 20
      1,24d0
      < c
      < c
      < d
      < bab
      < d
      < baa
      < c
      < c
      < baa
      < baa
      < baa
      < aaf
      < c
      < baa
      < c
      < bab
      < aaf
      < aae
      < bab
      < aae
      < aae
      < aae
      < bab
      < bab
      1,24d
      @@ -1,24 +1,0 @@
      -c
      -c
      -d
      -bab
      -d
      -baa
      -c
      -c
      -baa
      -baa
      -baa
      -aaf
      -c
      -baa
      -c
      -bab
      -aaf
      -aae
      -bab
      -aae
      -aae
      -aae
      -bab
      -bab
      - d
      - bab
      - d
      - baa
      - c
      - c
      - baa
      - baa
      - baa
      - aaf
      - c
      - baa
      - c
      - bab
      - aaf
      - aae
      - bab
      - aae
      - aae
      - aae
      - bab
      - bab
      # 21
      1c1,3
      < bab
      ---
      > d
      > c
      > c
      3a6,7
      > baa
      > aae
      5a10
      > bab
      8,16c13,17
      < aaf
      < aaf
      < baa
      < d
      < d
      < baa
      < baa
      < c
      < bab
      ---
      > bab
      > aae
      > aaf
      > aaf
      > aaf
      8,16c
      bab
      aae
      aaf
      aaf
      aaf
      .
      5a
      bab
      .
      3a
      baa
      aae
      .
      1c
      d
      c
      c
      .
      @@ -1,18 +1,19 @@
      -bab
      +d
      +c
      +c
       baa
       baa
      +baa
      +aae
       bab
       bab
      +bab
       d
       aaf
      -aaf
      -aaf
      -baa
      -d
      -d
      -baa
      -baa
      -c
      -bab
      +bab
      +aae
      +aaf
      +aaf
      +aaf
       aaf
       aae
      + c
      + c
        baa
        baa
      + baa
      + aae
        bab
        bab
      + bab
        d
        aaf
      - aaf
      - aaf
      - baa
      - d
      - d
      - baa
      - baa
      - c
      - bab
      + bab
      + aae
      + aaf
      + aaf
      + aaf
        aaf
        aae
      # 22
      1d0
      < bab
      3,4d1
      < aaf
      < bab
      6d2
      < c
      8,10c4,8
      < aae
      < aaf
      < baa
      ---
      > baa
      > d
      > aae
      > c
      > aae
      11a10,13
      > bab
      > bab
      > c
      > aae
      11a
      bab
      bab
      c
      aae
      .
      8,10c
      baa
      d
      aae
      c
      aae
      .
      6d
      3,4d
      1d
      @@ -1,11 +1,13 @@
      -bab
       c
      -aaf
      -bab
       baa
      -c
       aae
      -aae
      -aaf
      -baa
      +baa
      +d
      +aae
      +c
      +aae
       bab
      +bab
      +bab
      +c
      +aae
      - aaf
      - bab
        baa
      - c
        aae
      - aae
      - aaf
      - baa
      + baa
      + d
      + aae
      + c
      + aae
        bab
      + bab
      + bab
      + c
      + aae
      # 23
      1c1,2
      < aaf
      ---
      > bab
      > c
      2a4,5
      > baa
      > bab
      4,5c7
      < bab
      < d
      ---
      > aaf
      4,5c
      aaf
      .
      2a
      baa
      bab
      .
      1c
      bab
      c
      .
      @@ -1,5 +1,7 @@
      -aaf
      +bab
      +c
       baa
      +baa
      +bab
       c
      -bab
      -d
      +aaf
      + c
        baa
      + baa
      + bab
        c
      - bab
      - d
      + aaf
      # 24
      1,24d0
      < baa
      < c
      < d
      < bab
      < bab
      < baa
      < baa
      < baa
      < bab
      < aaf
      < aae
      < baa
      < c
      < aae
      < aae
      < aaf
      < bab
      < d
      < bab
      < baa
      < aaf
      < d
      < bab
      < aaf
      1,24d
      @@ -1,24 +1,0 @@
      -baa
      -c
      -d
      -bab
      -bab
      -baa
      -baa
      -baa
      -bab
      -aaf
      -aae
      -baa
      -c
      -aae
      -aae
      -aaf
      -bab
      -d
      -bab
      -baa
      -aaf
      -d
      -bab
      -aaf
      - d
      - bab
      - bab
      - baa
      - baa
      - baa
      - bab
      - aaf
      - aae
      - baa
      - c
      - aae
      - aae
      - aaf
      - bab
      - d
      - bab
      - baa
      - aaf
      - d
      - bab
      - aaf
      # 25
      1,6c1,4
      < baa
      < aae
      < baa
      < bab
      < aae
      < aae
      ---
      > aaf
      > c
      > c
      > baa
      7a6
      > aaf
      9,10c8,14
      < bab
      < aaf
      ---
      > d
      > c
      > c
      > c
      > aae
      > aaf
      > d
      12c16,17
      < bab
      ---
      > baa
      > aaf
      14,15d18
      < aae
      < aae
      17,18d19
      < bab
      < d
      17,18d
      14,15d
      12c
      baa
      aaf
      .
      9,10c
      d
      c
      c
      c
      aae
      aaf
      d
      .
      7a
      aaf
      .
      1,6c
      aaf
      c
      c
      baa
      .
      @@ -1,18 +1,19 @@
      -baa
      -aae
      -baa
      -bab
      -aae
      -aae
      +aaf
      +c
      +c
      +baa
       d
      +aaf
       c
      -bab
      -aaf
      +d
      +c
      +c
      +c
      +aae
      +aaf
      +d
       c
      -bab
      +baa
      +aaf
       baa
      -aae
      -aae
       aaf
      -bab
      -d
      - baa
      - bab
      - aae
      - aae
      + aaf
      + c
      + c
      + baa
        d
      + aaf
        c
      - bab
      - aaf
      + d
      + c
      + c
      + c
      + aae
      + aaf
      + d
        c
      - bab
      + baa
      + aaf
        baa
      - aae
      - aae
        aaf
      - bab
      - d
      # 26
      1,4c1,9
      < aae
      < bab
      < aaf
      < bab
      ---
      > baa
      > baa
      > aae
      > aae
      > aaf
      > aae
      > baa
      > bab
      > d
      6,11c11,13
      < c
      < bab
      < aaf
      < c
      < aaf
      < aaf
      ---
      > aaf
      > bab
      > d
      6,11c
      aaf
      bab
      d
      .
      1,4c
      baa
      baa
      aae
      aae
      aaf
      aae
      baa
      bab
      d
      .
      @@ -1,11 +1,13 @@
      -aae
      -bab
      -aaf
      -bab
      +baa
      +baa
      +aae
      +aae
      +aaf
      +aae
      +baa
      +bab
      +d
       c
      -c
      -bab
      -aaf
      -c
      -aaf
      -aaf
      +aaf
      +bab
      +d
      - aaf
      - bab
      + baa
      + baa
      + aae
      + aae
      + aaf
      + aae
      + baa
      + bab
      + d
        c
      - c
      - bab
      - aaf
      - c
      - aaf
      - aaf
      + aaf
      + bab
      + d
      # 27
      1,3c1
      < d
      < aae
      < c
      ---
      > baa
      5c3,6
      < aaf
      ---
      > baa
      > aae
      > aae
      > d
      5c
      baa
      aae
      aae
      d
      .
      1,3c
      baa
      .
      @@ -1,5 +1,6 @@
      -d
      -aae
      -c
      +baa
       bab
      -aaf
      +baa
      +aae
      +aae
      +d
      - c
      + baa
        bab
      - aaf
      + baa
      + aae
      + aae
      + d
      # 28
      1,24d0
      < d
      < bab
      < d
      < aaf
      < aae
      < baa
      < c
      < bab
      < d
      < aaf
      < d
      < d
      < c
      < d
      < aaf
      < aaf
      < bab
      < c
      < c
      < aaf
      < c
      < c
      < c
      < aaf
      1,24d
      @@ -1,24 +1,0 @@
      -d
      -bab
      -d
      -aaf
      -aae
      -baa
      -c
      -bab
      -d
      -aaf
      -d
      -d
      -c
      -d
      -aaf
      -aaf
      -bab
      -c
      -c
      -aaf
      -c
      -c
      -c
      -aaf
      - d
      - aaf
      - aae
      - baa
      - c
      - bab
      - d
      - aaf
      - d
      - d
      - c
      - d
      - aaf
      - aaf
      - bab
      - c
      - c
      - aaf
      - c
      - c
      - c
      - aaf
      # 29
      1,4c1,2
      < c
      < aae
      < baa
      < aaf
      ---
      > d
      > bab
      8,12c6,15
      < aae
      < d
      < aaf
      < bab
      < baa
      ---
      > aaf
      > baa
      > baa
      > aae
      > c
      > bab
      > c
      > aaf
      > c
      > aae
      14,16c17,18
      < d
      < aaf
      < aaf
      ---
      > bab
      > aae
      14,16c
      bab
      aae
      .
      8,12c
      aaf
      baa
      baa
      aae
      c
      bab
      c
      aaf
      c
      aae
      .
      1,4c
      d
      bab
      .
      @@ -1,17 +1,19 @@
      -c
      -aae
      -baa
      -aaf
      +d
      +bab
       c
       aae
       aaf
      -aae
      -d
      -aaf
      -bab
      -baa
      +aaf
      +baa
      +baa
      +aae
      +c
      +bab
      +c
      +aaf
      +c
      +aae
       baa
      -d
      -aaf
      -aaf
      +bab
      +aae
       bab
      - baa
      - aaf
      + d
      + bab
        c
        aae
        aaf
      - aae
      - d
      - aaf
      - bab
      - baa
      + aaf
      + baa
      + baa
      + aae
      + c
      + bab
      + c
      + aaf
      + c
      + aae
        baa
      - d
      - aaf
      - aaf
      + bab
      + aae
        bab
      # 30
      1,5d0
      < bab
      < bab
      < aaf
      < aaf
      < aaf
      8c3,6
      < c
      ---
      > aae
      > aae
      > aae
      > aae
      10c8
      < aaf
      ---
      > d
      11a10,13
      > c
      > baa
      > baa
      > d
      11a
      c
      baa
      baa
      d
      .
      10c
      d
      .
      8c
      aae
      aae
      aae
      aae
      .
      1,5d
      @@ -1,11 +1,13 @@
      -bab
      -bab
      -aaf
      -aaf
      -aaf
       d
       aae
      -c
      +aae
      +aae
      +aae
      +aae
       d
      -aaf
      +d
       baa
      +c
      +baa
      +baa
      +d
      - aaf
      - aaf
      - aaf
        d
        aae
      - c
      + aae
      + aae
      + aae
      + aae
        d
      - aaf
      + d
        baa
      + c
      + baa
      + baa
      + d
      # 1
      1,14c1,3
      < a  b
      < c
      < baa
      < a  b
      < x1
      < a b
      < x1
      < x1
      < aae
      < aae
      < a b
      < c
      < c
      < a  b
      ---
      > ab
      > y1
      >  a b
      1,14c1,3
      < a  b
      < c
      < baa
      < a  b
      < x1
      < a b
      < x1
      < x1
      < aae
      < aae
      < a b
      < c
      < c
      < a  b
      ---
      > ab
      > y1
      >  a b
      2,13c2
      < c
      < baa
      < a  b
      < x1
      < a b
      < x1
      < x1
      < aae
      < aae
      < a b
      < c
      < c
      ---
      > y1
      a:1,14 c b:1,3
      < a  b
      < c
      < baa
      < a  b
      < x1
      < a b
      < x1
      < x1
      < aae
      < aae
      < a b
      < c
      < c
      < a  b
      ---
      > ab
      > y1
      >  a b
      c1 14
      ab
      y1
       a b
      .
      14a15,17
      > ab
      > y1
      >  a b
      15,17d14
      < ab
      < y1
      # 2
      1,4c1
      < a b
      < a  b
      < c
      < a  b
      ---
      > ab
      6c3,9
      < x1
      ---
      > ab
      >  a b
      > y1
      > a	b
      > a	b
      > y1
      > a	b
      8a12,14
      > y1
      > aaf
      > aaf
      9a16,18
      > c
      >  a b
      >  a b
      0a1,5
      > ab
      > baa
      > ab
      >  a b
      > y1
      3c8
      < c
      ---
      > y1
      6d10
      < x1
      7a12,14
      > y1
      > aaf
      > aaf
      9c16,18
      < aae
      ---
      > c
      >  a b
      >  a b
      1a2
      > baa
      3d3
      < c
      4a5,9
      > y1
      > a	b
      > a	b
      > y1
      > a	b
      6d10
      < x1
      7a12,14
      > y1
      > aaf
      > aaf
      9c16,18
      < aae
      ---
      > c
      >  a b
      >  a b
      a:1,4 c b:1
      < a b
      < a  b
      < c
      < a  b
      ---
      > ab
      a:6 c b:3,9
      < x1
      ---
      > ab
      >  a b
      > y1
      > a	b
      > a	b
      > y1
      > a	b
      a:8 a b:12,14
      > y1
      > aaf
      > aaf
      a:9 a b:16,18
      > c
      >  a b
      >  a b
      c1 4
      ab
      .
      c6
      ab
       a b
      y1
      a	b
      a	b
      y1
      a	b
      .
      a8
      y1
      aaf
      aaf
      .
      a9
      c
       a b
       a b
      .
      9a10,27
      > ab
      > baa
      > ab
      >  a b
      > y1
      > a	b
      > a	b
      > y1
      > a	b
      > baa
      > baa
      > y1
      > aaf
      > aaf
      > baa
      > c
      >  a b
      >  a b
      10,27d9
      < ab
      < baa
      # 3
      1,4c1,13
      < x1
      < c
      < a b
      < a  b
      ---
      > a	b
      > y1
      > aaf
      >  a b
      > aaf
      >  a b
      > y1
      > aaf
      > a	b
      > baa
      > a	b
      > ab
      >  a b
      1,2d0
      < x1
      < c
      3a2,8
      > y1
      > aaf
      >  a b
      > aaf
      >  a b
      > y1
      > aaf
      4a10,13
      > baa
      > a	b
      > ab
      >  a b
      1,2c1,11
      < x1
      < c
      ---
      > a	b
      > y1
      > aaf
      >  a b
      > aaf
      >  a b
      > y1
      > aaf
      > a	b
      > baa
      > a	b
      a:1,4 c b:1,13
      < x1
      < c
      < a b
      < a  b
      ---
      > a	b
      > y1
      > aaf
      >  a b
      > aaf
      >  a b
      > y1
      > aaf
      > a	b
      > baa
      > a	b
      > ab
      >  a b
      c1 4
      a	b
      y1
      aaf
       a b
      aaf
       a b
      y1
      aaf
      a	b
      baa
      a	b
      ab
       a b
      .
      4a5,17
      > a	b
      > y1
      > aaf
      >  a b
      > aaf
      >  a b
      > y1
      > aaf
      > a	b
      > baa
      > a	b
      > ab
      >  a b
      5,17d4
      < a	b
      < y1
      # 4
      1,7c1,5
      < x1
      < a  b
      < a  b
      < a  b
      < x1
      < aae
      < x1
      ---
      >  a b
      > ab
      > y1
      >  a b
      > a	b
      10,19c8
      < aae
      < a  b
      < a b
      < a  b
      < a  b
      < c
      < a  b
      < aae
      < a b
      < aae
      ---
      > a	b
      1c1,4
      < x1
      ---
      >  a b
      > ab
      > y1
      >  a b
      3,7d5
      < a  b
      < a  b
      < x1
      < aae
      < x1
      10d7
      < aae
      12,19d8
      < a b
      < a  b
      < a  b
      < c
      < a  b
      < aae
      < a b
      < aae
      1d0
      < x1
      3a3
      > y1
      5,10d4
      < x1
      < aae
      < x1
      < c
      < baa
      < aae
      12,14d5
      < a b
      < a  b
      < a  b
      16,17c7
      < a  b
      < aae
      ---
      > baa
      19d8
      < aae
      a:1,7 c b:1,5
      < x1
      < a  b
      < a  b
      < a  b
      < x1
      < aae
      < x1
      ---
      >  a b
      > ab
      > y1
      >  a b
      > a	b
      a:10,19 c b:8
      < aae
      < a  b
      < a b
      < a  b
      < a  b
      < c
      < a  b
      < aae
      < a b
      < aae
      ---
      > a	b
      c1 7
       a b
      ab
      y1
       a b
      a	b
      .
      c10 19
      a	b
      .
      19a20,27
      >  a b
      > ab
      > y1
      >  a b
      > a	b
      > c
      > baa
      > a	b
      20,27d19
      <  a b
      < ab
      # 5
      1,14c1,3
      < c
      < c
      < baa
      < a  b
      < baa
      < a b
      < baa
      < a  b
      < baa
      < aae
      < x1
      < aae
      < c
      < a b
      ---
      > y1
      > y1
      >  a b
      1,14c1,3
      < c
      < c
      < baa
      < a  b
      < baa
      < a b
      < baa
      < a  b
      < baa
      < aae
      < x1
      < aae
      < c
      < a b
      ---
      > y1
      > y1
      >  a b
      1,13c1,2
      < c
      < c
      < baa
      < a  b
      < baa
      < a b
      < baa
      < a  b
      < baa
      < aae
      < x1
      < aae
      < c
      ---
      > y1
      > y1
      a:1,14 c b:1,3
      < c
      < c
      < baa
      < a  b
      < baa
      < a b
      < baa
      < a  b
      < baa
      < aae
      < x1
      < aae
      < c
      < a b
      ---
      > y1
      > y1
      >  a b
      c1 14
      y1
      y1
       a b
      .
      14a15,17
      > y1
      > y1
      >  a b
      15,17d14
      < y1
      < y1
      # 6
      0a1,4
      > c
      > ab
      > ab
      >  a b
      2c6
      < a  b
      ---
      > ab
      4,8c8,15
      < a  b
      < a  b
      < x1
      < a b
      < x1
      ---
      > ab
      > ab
      > baa
      > ab
      > aaf
      > aaf
      > baa
      > y1
      9a17,18
      >  a b
      > y1
      0a1,4
      > c
      > ab
      > ab
      >  a b
      2c6
      < a  b
      ---
      > ab
      4,8c8,15
      < a  b
      < a  b
      < x1
      < a b
      < x1
      ---
      > ab
      > ab
      > baa
      > ab
      > aaf
      > aaf
      > baa
      > y1
      9a17,18
      >  a b
      > y1
      0a1,4
      > c
      > ab
      > ab
      >  a b
      6c10
      < x1
      ---
      > baa
      8c12,15
      < x1
      ---
      > aaf
      > aaf
      > baa
      > y1
      9a17,18
      >  a b
      > y1
      a:0 a b:1,4
      > c
      > ab
      > ab
      >  a b
      a:2 c b:6
      < a  b
      ---
      > ab
      a:4,8 c b:8,15
      < a  b
      < a  b
      < x1
      < a b
      < x1
      ---
      > ab
      > ab
      > baa
      > ab
      > aaf
      > aaf
      > baa
      > y1
      a:9 a b:17,18
      >  a b
      > y1
      a0
      c
      ab
      ab
       a b
      .
      c2
      ab
      .
      c4 8
      ab
      ab
      baa
      ab
      aaf
      aaf
      baa
      y1
      .
      a9
       a b
      y1
      .
      9a10,27
      > c
      > ab
      > ab
      >  a b
      > baa
      > ab
      > c
      > ab
      > ab
      > baa
      > ab
      > aaf
      > aaf
      > baa
      > y1
      > c
      >  a b
      > y1
      10,27d9
      < c
      < ab
      # 7
      1d0
      < baa
      3,4c2,13
      < a b
      < a  b
      ---
      > y1
      > aaf
      >  a b
      > a	b
      >  a b
      > baa
      > y1
      > baa
      > baa
      >  a b
      >  a b
      >  a b
      1d0
      < baa
      2a2,4
      > y1
      > aaf
      >  a b
      4c6,13
      < a  b
      ---
      >  a b
      > baa
      > y1
      > baa
      > baa
      >  a b
      >  a b
      >  a b
      1d0
      < baa
      2a2,11
      > y1
      > aaf
      >  a b
      > a	b
      >  a b
      > baa
      > y1
      > baa
      > baa
      >  a b
      a:1 d b:0
      < baa
      a:3,4 c b:2,13
      < a b
      < a  b
      ---
      > y1
      > aaf
      >  a b
      > a	b
      >  a b
      > baa
      > y1
      > baa
      > baa
      >  a b
      >  a b
      >  a b
      d1
      c3 4
      y1
      aaf
       a b
      a	b
       a b
      baa
      y1
      baa
      baa
       a b
       a b
       a b
      .
      4a5,17
      > c
      > y1
      > aaf
      >  a b
      > a	b
      >  a b
      > baa
      > y1
      > baa
      > baa
      >  a b
      >  a b
      >  a b
      5,17d4
      < c
      < y1
      # 8
      1,11c1,4
      < aae
      < a  b
      < a  b
      < a  b
      < baa
      < aae
      < aae
      < a b
      < x1
      < aae
      < a b
      ---
      > aaf
      > ab
      > y1
      >  a b
      13,18c6,7
      < a  b
      < a b
      < a b
      < a b
      < baa
      < x1
      ---
      > c
      >  a b
      1,11c1,4
      < aae
      < a  b
      < a  b
      < a  b
      < baa
      < aae
      < aae
      < a b
      < x1
      < aae
      < a b
      ---
      > aaf
      > ab
      > y1
      >  a b
      13,18c6,7
      < a  b
      < a b
      < a b
      < a b
      < baa
      < x1
      ---
      > c
      >  a b
      1c1
      < aae
      ---
      > aaf
      2a3
      > y1
      4,11d4
      < a  b
      < baa
      < aae
      < aae
      < a b
      < x1
      < aae
      < a b
      12a6
      > c
      14,18d7
      < a b
      < a b
      < a b
      < baa
      < x1
      a:1,11 c b:1,4
      < aae
      < a  b
      < a  b
      < a  b
      < baa
      < aae
      < aae
      < a b
      < x1
      < aae
      < a b
      ---
      > aaf
      > ab
      > y1
      >  a b
      a:13,18 c b:6,7
      < a  b
      < a b
      < a b
      < a b
      < baa
      < x1
      ---
      > c
      >  a b
      c1 11
      aaf
      ab
      y1
       a b
      .
      c13 18
      c
       a b
      .
      19a20,27
      > aaf
      > ab
      > y1
      >  a b
      > c
      > c
      >  a b
      > baa
      20,27d19
      < aaf
      < ab
      # 9
      1,2d0
      < a  b
      < c
      4,10d1
      < a  b
      < a b
      < a  b
      < a b
      < baa
      < x1
      < aae
      12,14c3
      < a b
      < c
      < x1
      ---
      >  a b
      1,2d0
      < a  b
      < c
      4,10d1
      < a  b
      < a b
      < a  b
      < a b
      < baa
      < x1
      < aae
      12,14c3
      < a b
      < c
      < x1
      ---
      >  a b
      1,2d0
      < a  b
      < c
      4,10d1
      < a  b
      < a b
      < a  b
      < a b
      < baa
      < x1
      < aae
      13,14d3
      < c
      < x1
      a:1,2 d b:0
      < a  b
      < c
      a:4,10 d b:1
      < a  b
      < a b
      < a  b
      < a b
      < baa
      < x1
      < aae
      a:12,14 c b:3
      < a b
      < c
      < x1
      ---
      >  a b
      d1 2
      d4 10
      c12 14
       a b
      .
      14a15,17
      > baa
      > c
      >  a b
      15,17d14
      < baa
      < c
      # 10
      1,2c1,10
      < a  b
      < a  b
      ---
      > a	b
      > aaf
      > baa
      > baa
      > ab
      >  a b
      > a	b
      > a	b
      >  a b
      > y1
      4c12
      < a b
      ---
      > ab
      6,9c14,15
      < x1
      < c
      < a  b
      < x1
      ---
      > baa
      > y1
      1a2,6
      > aaf
      > baa
      > baa
      > ab
      >  a b
      3d7
      < c
      4a9,10
      >  a b
      > y1
      6c12
      < x1
      ---
      > ab
      8,9c14,15
      < a  b
      < x1
      ---
      > baa
      > y1
      1a2,4
      > aaf
      > baa
      > baa
      3d5
      < c
      4a7,10
      > a	b
      > a	b
      >  a b
      > y1
      6,7d11
      < x1
      < c
      9c13,15
      < x1
      ---
      > c
      > baa
      > y1
      a:1,2 c b:1,10
      < a  b
      < a  b
      ---
      > a	b
      > aaf
      > baa
      > baa
      > ab
      >  a b
      > a	b
      > a	b
      >  a b
      > y1
      a:4 c b:12
      < a b
      ---
      > ab
      a:6,9 c b:14,15
      < x1
      < c
      < a  b
      < x1
      ---
      > baa
      > y1
      c1 2
      a	b
      aaf
      baa
      baa
      ab
       a b
      a	b
      a	b
       a b
      y1
      .
      c4
      ab
      .
      c6 9
      baa
      y1
      .
      9a10,24
      > a	b
      > aaf
      > baa
      > baa
      > ab
      >  a b
      > a	b
      > a	b
      >  a b
      > y1
      > c
      > ab
      > c
      > baa
      > y1
      10,24d9
      < a	b
      < aaf
      # 11
      1c1,2
      < a b
      ---
      >  a b
      >  a b
      3,4c4,10
      < a b
      < a b
      ---
      > baa
      > y1
      > c
      > y1
      > c
      > a	b
      > y1
      1c1,2
      < a b
      ---
      >  a b
      >  a b
      2a4,8
      > baa
      > y1
      > c
      > y1
      > c
      4c10
      < a b
      ---
      > y1
      1a2
      >  a b
      2a4,8
      > baa
      > y1
      > c
      > y1
      > c
      4c10
      < a b
      ---
      > y1
      a:1 c b:1,2
      < a b
      ---
      >  a b
      >  a b
      a:3,4 c b:4,10
      < a b
      < a b
      ---
      > baa
      > y1
      > c
      > y1
      > c
      > a	b
      > y1
      c1
       a b
       a b
      .
      c3 4
      baa
      y1
      c
      y1
      c
      a	b
      y1
      .
      4a5,14
      >  a b
      >  a b
      > c
      > baa
      > y1
      > c
      > y1
      > c
      > a	b
      > y1
      5,14d4
      <  a b
      <  a b
      # 12
      1,19c1,5
      < x1
      < a  b
      < a  b
      < a b
      < a b
      < aae
      < x1
      < aae
      < a b
      < baa
      < x1
      < aae
      < a  b
      < x1
      < aae
      < a b
      < baa
      < c
      < baa
      ---
      > y1
      > aaf
      >  a b
      > baa
      > aaf
      1,19c1,5
      < x1
      < a  b
      < a  b
      < a b
      < a b
      < aae
      < x1
      < aae
      < a b
      < baa
      < x1
      < aae
      < a  b
      < x1
      < aae
      < a b
      < baa
      < c
      < baa
      ---
      > y1
      > aaf
      >  a b
      > baa
      > aaf
      1c1,2
      < x1
      ---
      > y1
      > aaf
      3,19c4,5
      < a  b
      < a b
      < a b
      < aae
      < x1
      < aae
      < a b
      < baa
      < x1
      < aae
      < a  b
      < x1
      < aae
      < a b
      < baa
      < c
      < baa
      ---
      > baa
      > aaf
      a:1,19 c b:1,5
      < x1
      < a  b
      < a  b
      < a b
      < a b
      < aae
      < x1
      < aae
      < a b
      < baa
      < x1
      < aae
      < a  b
      < x1
      < aae
      < a b
      < baa
      < c
      < baa
      ---
      > y1
      > aaf
      >  a b
      > baa
      > aaf
      c1 19
      y1
      aaf
       a b
      baa
      aaf
      .
      19a20,24
      > y1
      > aaf
      >  a b
      > baa
      > aaf
      20,24d19
      < y1
      < aaf
      # 13
      1,14d0
      < x1
      < baa
      < baa
      < a b
      < c
      < a  b
      < baa
      < a b
      < a  b
      < baa
      < baa
      < x1
      < c
      < x1
      1,14d0
      < x1
      < baa
      < baa
      < a b
      < c
      < a  b
      < baa
      < a b
      < a  b
      < baa
      < baa
      < x1
      < c
      < x1
      1,14d0
      < x1
      < baa
      < baa
      < a b
      < c
      < a  b
      < baa
      < a b
      < a  b
      < baa
      < baa
      < x1
      < c
      < x1
      a:1,14 d b:0
      < x1
      < baa
      < baa
      < a b
      < c
      < a  b
      < baa
      < a b
      < a  b
      < baa
      < baa
      < x1
      < c
      < x1
      d1 14
      # 14
      1,7c1,2
      < c
      < a b
      < c
      < a b
      < aae
      < x1
      < a  b
      ---
      > aaf
      > baa
      9c4,15
      < a  b
      ---
      > baa
      > y1
      >  a b
      > c
      > aaf
      > ab
      >  a b
      > baa
      >  a b
      > aaf
      > ab
      > a	b
      1,7c1,2
      < c
      < a b
      < c
      < a b
      < aae
      < x1
      < a  b
      ---
      > aaf
      > baa
      8a4,14
      > baa
      > y1
      >  a b
      > c
      > aaf
      > ab
      >  a b
      > baa
      >  a b
      > aaf
      > ab
      1c1,5
      < c
      ---
      > aaf
      > baa
      > baa
      > baa
      > y1
      3a8
      > aaf
      5,6d9
      < aae
      < x1
      8a12,14
      >  a b
      > aaf
      > ab
      a:1,7 c b:1,2
      < c
      < a b
      < c
      < a b
      < aae
      < x1
      < a  b
      ---
      > aaf
      > baa
      a:9 c b:4,15
      < a  b
      ---
      > baa
      > y1
      >  a b
      > c
      > aaf
      > ab
      >  a b
      > baa
      >  a b
      > aaf
      > ab
      > a	b
      c1 7
      aaf
      baa
      .
      c9
      baa
      y1
       a b
      c
      aaf
      ab
       a b
      baa
       a b
      aaf
      ab
      a	b
      .
      9a10,24
      > aaf
      > baa
      > baa
      > baa
      > y1
      >  a b
      > c
      > aaf
      > ab
      >  a b
      > baa
      >  a b
      > aaf
      > ab
      > a	b
      10,24d9
      < aaf
      < baa
      # 15
      0a1,4
      > aaf
      >  a b
      > c
      > ab
      1a6
      > y1
      3,4c8,9
      < a b
      < a b
      ---
      > a	b
      > ab
      0a1,4
      > aaf
      >  a b
      > c
      > ab
      1a6
      > y1
      4c9
      < a b
      ---
      > ab
      0a1,4
      > aaf
      >  a b
      > c
      > ab
      1a6
      > y1
      a:0 a b:1,4
      > aaf
      >  a b
      > c
      > ab
      a:1 a b:6
      > y1
      a:3,4 c b:8,9
      < a b
      < a b
      ---
      > a	b
      > ab
      a0
      aaf
       a b
      c
      ab
      .
      a1
      y1
      .
      c3 4
      a	b
      ab
      .
      4a5,13
      > aaf
      >  a b
      > c
      > ab
      > baa
      > y1
      > baa
      > a	b
      > ab
      5,13d4
      < aaf
      <  a b
      # 16
      2,5d1
      < a b
      < a  b
      < a b
      < c
      7,19c3,4
      < baa
      < c
      < aae
      < baa
      < c
      < a b
      < a b
      < c
      < c
      < x1
      < c
      < baa
      < c
      ---
      >  a b
      > ab
      2,5d1
      < a b
      < a  b
      < a b
      < c
      7,19c3,4
      < baa
      < c
      < aae
      < baa
      < c
      < a b
      < a b
      < c
      < c
      < x1
      < c
      < baa
      < c
      ---
      >  a b
      > ab
      2,5d1
      < a b
      < a  b
      < a b
      < c
      7,11d2
      < baa
      < c
      < aae
      < baa
      < c
      14,19d4
      < c
      < c
      < x1
      < c
      < baa
      < c
      a:2,5 d b:1
      < a b
      < a  b
      < a b
      < c
      a:7,19 c b:3,4
      < baa
      < c
      < aae
      < baa
      < c
      < a b
      < a b
      < c
      < c
      < x1
      < c
      < baa
      < c
      ---
      >  a b
      > ab
      d2 5
      c7 19
       a b
      ab
      .
      19a20,23
      > baa
      > baa
      >  a b
      > ab
      20,23d19
      < baa
      < baa
      # 17
      1c1,14
      < aae
      ---
      > ab
      >  a b
      > ab
      > ab
      > c
      > ab
      > c
      > ab
      > baa
      >  a b
      > aaf
      > ab
      > a	b
      > a	b
      3,14c16,19
      < baa
      < a b
      < a  b
      < a  b
      < a b
      < aae
      < aae
      < baa
      < aae
      < baa
      < baa
      < c
      ---
      > ab
      > a	b
      > a	b
      > a	b
      1,3c1,12
      < aae
      < baa
      < baa
      ---
      > ab
      >  a b
      > ab
      > ab
      > c
      > ab
      > c
      > ab
      > baa
      >  a b
      > aaf
      > ab
      5a15,16
      > baa
      > ab
      8,14c19
      < aae
      < aae
      < baa
      < aae
      < baa
      < baa
      < c
      ---
      > a	b
      1,3c1,9
      < aae
      < baa
      < baa
      ---
      > ab
      >  a b
      > ab
      > ab
      > c
      > ab
      > c
      > ab
      > baa
      4a11
      > aaf
      8,14c15,19
      < aae
      < aae
      < baa
      < aae
      < baa
      < baa
      < c
      ---
      > baa
      > ab
      > a	b
      > a	b
      > a	b
      a:1 c b:1,14
      < aae
      ---
      > ab
      >  a b
      > ab
      > ab
      > c
      > ab
      > c
      > ab
      > baa
      >  a b
      > aaf
      > ab
      > a	b
      > a	b
      a:3,14 c b:16,19
      < baa
      < a b
      < a  b
      < a  b
      < a b
      < aae
      < aae
      < baa
      < aae
      < baa
      < baa
      < c
      ---
      > ab
      > a	b
      > a	b
      > a	b
      c1
      ab
       a b
      ab
      ab
      c
      ab
      c
      ab
      baa
       a b
      aaf
      ab
      a	b
      a	b
      .
      c3 14
      ab
      a	b
      a	b
      a	b
      .
      14a15,33
      > ab
      >  a b
      > ab
      > ab
      > c
      > ab
      > c
      > ab
      > baa
      >  a b
      > aaf
      > ab
      > a	b
      > a	b
      > baa
      > ab
      > a	b
      > a	b
      > a	b
      15,33d14
      < ab
      <  a b
      # 18
      1,8c1
      < a  b
      < a b
      < c
      < a b
      < x1
      < a b
      < c
      < x1
      ---
      > a	b
      9a3,14
      > baa
      > ab
      > baa
      > a	b
      > ab
      > y1
      > aaf
      >  a b
      > ab
      > c
      > aaf
      > a	b
      1a2,5
      > baa
      > baa
      > ab
      > baa
      2a7,11
      > ab
      > y1
      > aaf
      >  a b
      > ab
      3a13
      > aaf
      5,9d14
      < x1
      < a b
      < c
      < x1
      < baa
      1a2,3
      > baa
      > baa
      3c5
      < c
      ---
      > baa
      5d6
      < x1
      6a8,11
      > y1
      > aaf
      >  a b
      > ab
      8,9c13,14
      < x1
      < baa
      ---
      > aaf
      > a	b
      a:1,8 c b:1
      < a  b
      < a b
      < c
      < a b
      < x1
      < a b
      < c
      < x1
      ---
      > a	b
      a:9 a b:3,14
      > baa
      > ab
      > baa
      > a	b
      > ab
      > y1
      > aaf
      >  a b
      > ab
      > c
      > aaf
      > a	b
      c1 8
      a	b
      .
      a9
      baa
      ab
      baa
      a	b
      ab
      y1
      aaf
       a b
      ab
      c
      aaf
      a	b
      .
      9a10,23
      > a	b
      > baa
      > baa
      > ab
      > baa
      > a	b
      > ab
      > y1
      > aaf
      >  a b
      > ab
      > c
      > aaf
      > a	b
      10,23d9
      < a	b
      < baa
      # 19
      1c1,7
      < a  b
      ---
      >  a b
      > y1
      > c
      > ab
      >  a b
      > y1
      > y1
      3,4c9
      < a b
      < x1
      ---
      > aaf
      1c1,7
      < a  b
      ---
      >  a b
      > y1
      > c
      > ab
      >  a b
      > y1
      > y1
      3,4c9
      < a b
      < x1
      ---
      > aaf
      2c2,3
      < baa
      ---
      > y1
      > c
      4c5,9
      < x1
      ---
      >  a b
      > y1
      > y1
      > baa
      > aaf
      a:1 c b:1,7
      < a  b
      ---
      >  a b
      > y1
      > c
      > ab
      >  a b
      > y1
      > y1
      a:3,4 c b:9
      < a b
      < x1
      ---
      > aaf
      c1
       a b
      y1
      c
      ab
       a b
      y1
      y1
      .
      c3 4
      aaf
      .
      4a5,13
      >  a b
      > y1
      > c
      > ab
      >  a b
      > y1
      > y1
      > baa
      > aaf
      5,13d4
      <  a b
      < y1
      # 20
      1,5c1
      < a b
      < a b
      < a  b
      < x1
      < a  b
      ---
      >  a b
      7,19c3,4
      < a b
      < a b
      < baa
      < baa
      < baa
      < c
      < a b
      < baa
      < a b
      < x1
      < c
      < aae
      < x1
      ---
      >  a b
      > ab
      1,5c1
      < a b
      < a b
      < a  b
      < x1
      < a  b
      ---
      >  a b
      7,19c3,4
      < a b
      < a b
      < baa
      < baa
      < baa
      < c
      < a b
      < baa
      < a b
      < x1
      < c
      < aae
      < x1
      ---
      >  a b
      > ab
      2,5d1
      < a b
      < a  b
      < x1
      < a  b
      9,19d4
      < baa
      < baa
      < baa
      < c
      < a b
      < baa
      < a b
      < x1
      < c
      < aae
      < x1
      a:1,5 c b:1
      < a b
      < a b
      < a  b
      < x1
      < a  b
      ---
      >  a b
      a:7,19 c b:3,4
      < a b
      < a b
      < baa
      < baa
      < baa
      < c
      < a b
      < baa
      < a b
      < x1
      < c
      < aae
      < x1
      ---
      >  a b
      > ab
      c1 5
       a b
      .
      c7 19
       a b
      ab
      .
      19a20,23
      >  a b
      > baa
      >  a b
      > ab
      20,23d19
      <  a b
      < baa
      # 21
      1c1,5
      < x1
      ---
      > y1
      > y1
      > ab
      > ab
      > ab
      3,6c7
      < baa
      < x1
      < x1
      < a  b
      ---
      > a	b
      9c10
      < c
      ---
      >  a b
      11,14c12,19
      < a  b
      < a  b
      < baa
      < baa
      ---
      >  a b
      >  a b
      >  a b
      > c
      > ab
      > ab
      >  a b
      > ab
      1c1,5
      < x1
      ---
      > y1
      > y1
      > ab
      > ab
      > ab
      3,5d6
      < baa
      < x1
      < x1
      9c10
      < c
      ---
      >  a b
      11,14c12,19
      < a  b
      < a  b
      < baa
      < baa
      ---
      >  a b
      >  a b
      >  a b
      > c
      > ab
      > ab
      >  a b
      > ab
      1c1,5
      < x1
      ---
      > y1
      > y1
      > ab
      > ab
      > ab
      3,5d6
      < baa
      < x1
      < x1
      9c10
      < c
      ---
      >  a b
      13,14c14,19
      < baa
      < baa
      ---
      >  a b
      > c
      > ab
      > ab
      >  a b
      > ab
      a:1 c b:1,5
      < x1
      ---
      > y1
      > y1
      > ab
      > ab
      > ab
      a:3,6 c b:7
      < baa
      < x1
      < x1
      < a  b
      ---
      > a	b
      a:9 c b:10
      < c
      ---
      >  a b
      a:11,14 c b:12,19
      < a  b
      < a  b
      < baa
      < baa
      ---
      >  a b
      >  a b
      >  a b
      > c
      > ab
      > ab
      >  a b
      > ab
      c1
      y1
      y1
      ab
      ab
      ab
      .
      c3 6
      a	b
      .
      c9
       a b
      .
      c11 14
       a b
       a b
       a b
      c
      ab
      ab
       a b
      ab
      .
      14a15,33
      > y1
      > y1
      > ab
      > ab
      > ab
      > baa
      > a	b
      > c
      > c
      >  a b
      > baa
      >  a b
      >  a b
      >  a b
      > c
      > ab
      > ab
      >  a b
      > ab
      15,33d14
      < y1
      < y1
      # 22
      1,2d0
      < x1
      < a b
      4d1
      < x1
      6,9c3,14
      < a b
      < aae
      < aae
      < c
      ---
      > baa
      > ab
      >  a b
      > a	b
      > y1
      > ab
      > y1
      >  a b
      > a	b
      > baa
      > aaf
      >  a b
      1,2d0
      < x1
      < a b
      4d1
      < x1
      5a3,5
      > baa
      > ab
      >  a b
      7,9c7,14
      < aae
      < aae
      < c
      ---
      > y1
      > ab
      > y1
      >  a b
      > a	b
      > baa
      > aaf
      >  a b
      1,2d0
      < x1
      < a b
      4d1
      < x1
      5a3
      > baa
      7,9c5,14
      < aae
      < aae
      < c
      ---
      >  a b
      > a	b
      > y1
      > ab
      > y1
      >  a b
      > a	b
      > baa
      > aaf
      >  a b
      a:1,2 d b:0
      < x1
      < a b
      a:4 d b:1
      < x1
      a:6,9 c b:3,14
      < a b
      < aae
      < aae
      < c
      ---
      > baa
      > ab
      >  a b
      > a	b
      > y1
      > ab
      > y1
      >  a b
      > a	b
      > baa
      > aaf
      >  a b
      d1 2
      d4
      c6 9
      baa
      ab
       a b
      a	b
      y1
      ab
      y1
       a b
      a	b
      baa
      aaf
       a b
      .
      9a10,23
      > c
      > baa
      > baa
      > ab
      >  a b
      > a	b
      > y1
      > ab
      > y1
      >  a b
      > a	b
      > baa
      > aaf
      >  a b
      10,23d9
      < c
      < baa
      # 23
      0a1,2
      > aaf
      > y1
      1a4,6
      > a	b
      > c
      > y1
      3,4c8,9
      < a b
      < x1
      ---
      > y1
      > y1
      0a1,2
      > aaf
      > y1
      2d3
      < baa
      4c5,9
      < x1
      ---
      > c
      > y1
      > baa
      > y1
      > y1
      0a1,2
      > aaf
      > y1
      2d3
      < baa
      4c5,9
      < x1
      ---
      > c
      > y1
      > baa
      > y1
      > y1
      a:0 a b:1,2
      > aaf
      > y1
      a:1 a b:4,6
      > a	b
      > c
      > y1
      a:3,4 c b:8,9
      < a b
      < x1
      ---
      > y1
      > y1
      a0
      aaf
      y1
      .
      a1
      a	b
      c
      y1
      .
      c3 4
      y1
      y1
      .
      4a5,13
      > aaf
      > y1
      > c
      > a	b
      > c
      > y1
      > baa
      > y1
      > y1
      5,13d4
      < aaf
      < y1
      # 24
      1,19c1,4
      < baa
      < a b
      < a  b
      < x1
      < x1
      < baa
      < baa
      < baa
      < x1
      < c
      < aae
      < baa
      < a b
      < aae
      < aae
      < c
      < x1
      < a  b
      < x1
      ---
      > aaf
      > ab
      >  a b
      > a	b
      1c1,3
      < baa
      ---
      > aaf
      > ab
      >  a b
      3,19d4
      < a  b
      < x1
      < x1
      < baa
      < baa
      < baa
      < x1
      < c
      < aae
      < baa
      < a b
      < aae
      < aae
      < c
      < x1
      < a  b
      < x1
      1c1
      < baa
      ---
      > aaf
      4,12d3
      < x1
      < x1
      < baa
      < baa
      < baa
      < x1
      < c
      < aae
      < baa
      14,19d4
      < aae
      < aae
      < c
      < x1
      < a  b
      < x1
      a:1,19 c b:1,4
      < baa
      < a b
      < a  b
      < x1
      < x1
      < baa
      < baa
      < baa
      < x1
      < c
      < aae
      < baa
      < a b
      < aae
      < aae
      < c
      < x1
      < a  b
      < x1
      ---
      > aaf
      > ab
      >  a b
      > a	b
      c1 19
      aaf
      ab
       a b
      a	b
      .
      19a20,23
      > aaf
      > ab
      >  a b
      > a	b
      20,23d19
      < aaf
      < ab
      # 25
      2,9c2,6
      < aae
      < baa
      < x1
      < aae
      < aae
      < a  b
      < a b
      < x1
      ---
      > y1
      > ab
      > a	b
      >  a b
      > baa
      11,12c8,16
      < a b
      < x1
      ---
      >  a b
      >  a b
      > a	b
      > ab
      > c
      >  a b
      > y1
      > a	b
      > a	b
      13a18
      > y1
      2,6c2,9
      < aae
      < baa
      < x1
      < aae
      < aae
      ---
      > y1
      > ab
      > a	b
      >  a b
      > baa
      > c
      >  a b
      >  a b
      8,9c11
      < a b
      < x1
      ---
      > ab
      10a13,14
      >  a b
      > y1
      12c16
      < x1
      ---
      > a	b
      13a18
      > y1
      2,6c2,7
      < aae
      < baa
      < x1
      < aae
      < aae
      ---
      > y1
      > ab
      > a	b
      >  a b
      > baa
      > c
      9c10,11
      < x1
      ---
      > a	b
      > ab
      12c14,16
      < x1
      ---
      > y1
      > a	b
      > a	b
      13a18
      > y1
      a:2,9 c b:2,6
      < aae
      < baa
      < x1
      < aae
      < aae
      < a  b
      < a b
      < x1
      ---
      > y1
      > ab
      > a	b
      >  a b
      > baa
      a:11,12 c b:8,16
      < a b
      < x1
      ---
      >  a b
      >  a b
      > a	b
      > ab
      > c
      >  a b
      > y1
      > a	b
      > a	b
      a:13 a b:18
      > y1
      c2 9
      y1
      ab
      a	b
       a b
      baa
      .
      c11 12
       a b
       a b
      a	b
      ab
      c
       a b
      y1
      a	b
      a	b
      .
      a13
      y1
      .
      14a15,33
      > baa
      > y1
      > ab
      > a	b
      >  a b
      > baa
      > c
      >  a b
      >  a b
      > a	b
      > ab
      > c
      >  a b
      > y1
      > a	b
      > a	b
      > baa
      > y1
      > baa
      15,33d14
      < baa
      < y1
      empty alike
      one alike
      601c601
      < a---
      > ayc
      long lines alike
      cut at a NUL alike
      @@ -2,13 +2,13 @@
       2
       3
       4
      -5
      +x
       6
       7
       8
       9
       10
      -11
      +y
       12
       13
       14
        4
      - 5
      + x
        6
        7
        8
        9
        10
      - 11
      + y
        12
        13
        14
      @@ -2,7 +2,7 @@
       2
       3
       4
      -5
      +x
       6
       7
       8
      @@ -9,7 +9,7 @@
       9
       10
       11
      -12
      +y
       13
       14
       15
        4
      - 5
      + x
        6
        7
        8
      g1:9,15 - g2:9,15
        9
        10
        11
      - 12
      + y
        13
        14
        15
      @@ -2,7 +2,7 @@
       2
       3
       4
      -5
      +x
       6
       7
       8
      @@ -10,7 +10,7 @@
       10
       11
       12
      -13
      +y
       14
       15
       16
        4
      - 5
      + x
        6
        7
        8
      g1:10,16 - g2:10,16
        10
        11
        12
      - 13
      + y
        14
        15
        16
      1,2c1
      < c  b
      < b  f	
      ---
      > b  f	
      1a2
      > b  f	
      |
      1d0
      < 	bfe	
      0a1
      > 	bfe	
      |
      1d0
      < 	
      0a1
      > 	
      |
      h1:1 d h2:0
      < bübüzzbÿ
      h2:0 a h1:1
      > bübüzzbÿ
      |
      1d0
      < 	ü  abÿ	
      0a1
      > 	ü  abÿ	
      |
      1,2c1
      < ee afb d
      < eeafbd
      ---
      > eeafbd
      1a2
      > eeafbd
      |
      2d1
      < c ba 
      1a2
      > c ba 
      |
      2c2
      < x
      ---
      > y
      diff: cannot stat -: fd out of range or not open
      diff: cannot read/write /tmp/diff1N: inappropriate use of fd
            0
         1029
      end
      """

  @FOG_RC_RUN_298
  Scenario: sort orders pseudo-random lines as 9front's does under each of its flags, in memory and merged from temporary files
    When rc runs the script
      """
      mkdir /tmp/sr; cd /tmp/sr
      fn gen { awk -v 's='$1 'BEGIN { srand(s); split("a A b B 0 1 9 - . é ~ z", w, " ")
      	n = int(rand()*40); for (j = 0; j < n; j++) { m = int(rand()*8); l = ""
      	for (k = 0; k < m; k++) { r = rand(); l = l (r < 0.15 ? " " : r < 0.2 ? "\t" : w[int(rand()*12)+1]) }
      	print l } }' }
      for(i in `{seq 1 12}) {
      	gen $i >in
      	echo '#' $i
      	for(f in -m -f -d -i -r -n -g -u -fu -fr -dfi -b -nr -k2 -k2n -k1.2,1.3 -k2,2r '-t a' '-t a -k2' +1 +0.1 -M)
      		{ echo '=' $f; sort $f in }
      	sort -l 5 -T /tmp/sr in | sed 3q; sort -l 5 -u -T /tmp/sr -f in | sed 3q
      }
      echo end
      """
    Then it prints
      """
      # 1
      = -m




       
       
        
       z~.
       é	.-az
       éAé B
       é~99-0
      -0
      -B	~1-A
      .
      19aé-
      1b999
      9
      9B-é- 
      B0.  
      a.aab0A
      b--a 1z
      b1~- ba
      bz	0 
      bzB~
      b~.	
      za 1
      zéz
      zé~-b~é
      ézaé 
      = -f




       
       
        
       é	.-az
       éAé B
       é~99-0
       z~.
      -0
      -B	~1-A
      .
      19aé-
      1b999
      9
      9B-é- 
      a.aab0A
      b--a 1z
      B0.  
      b1~- ba
      bz	0 
      bzB~
      b~.	
      ézaé 
      za 1
      zéz
      zé~-b~é
      = -d


      .


       
       
        
       z~.
       é	.-az
       é~99-0
       éAé B
      -0
      19aé-
      1b999
      9
      9B-é- 
      -B	~1-A
      B0.  
      a.aab0A
      b~.	
      b1~- ba
      b--a 1z
      bz	0 
      bzB~
      za 1
      zé~-b~é
      zéz
      ézaé 
      = -i




       
       
        
       é	.-az
       éAé B
       z~.
       é~99-0
      -0
      -B	~1-A
      .
      19aé-
      1b999
      9
      9B-é- 
      B0.  
      a.aab0A
      b--a 1z
      b1~- ba
      bz	0 
      bzB~
      b~.	
      ézaé 
      za 1
      zéz
      zé~-b~é
      = -r
      ézaé 
      zé~-b~é
      zéz
      za 1
      b~.	
      bzB~
      bz	0 
      b1~- ba
      b--a 1z
      a.aab0A
      B0.  
      9B-é- 
      9
      1b999
      19aé-
      .
      -B	~1-A
      -0
       é~99-0
       éAé B
       é	.-az
       z~.
        
       
       




      = -n
      b--a 1z

       é~99-0

       
      a.aab0A
        
      -B	~1-A
      zé~-b~é
      .
      -0
      b~.	
       é	.-az
       éAé B
      za 1


      B0.  
      ézaé 
      bzB~
      zéz
       z~.
      b1~- ba
       
      bz	0 
      1b999
      9B-é- 
      9
      19aé-
      = -g
      b--a 1z

       é~99-0

       
      a.aab0A
        
      -B	~1-A
      zé~-b~é
      .
      -0
      b~.	
       é	.-az
       éAé B
      za 1


      B0.  
      ézaé 
      bzB~
      zéz
       z~.
      b1~- ba
       
      bz	0 
      1b999
      9B-é- 
      9
      19aé-
      = -u

       
        
       z~.
       é	.-az
       éAé B
       é~99-0
      -0
      -B	~1-A
      .
      19aé-
      1b999
      9
      9B-é- 
      B0.  
      a.aab0A
      b--a 1z
      b1~- ba
      bz	0 
      bzB~
      b~.	
      za 1
      zéz
      zé~-b~é
      ézaé 
      = -fu

       
        
       é	.-az
       éAé B
       é~99-0
       z~.
      -0
      -B	~1-A
      .
      19aé-
      1b999
      9
      9B-é- 
      a.aab0A
      b--a 1z
      B0.  
      b1~- ba
      bz	0 
      bzB~
      b~.	
      ézaé 
      za 1
      zéz
      zé~-b~é
      = -fr
      zé~-b~é
      zéz
      za 1
      ézaé 
      b~.	
      bzB~
      bz	0 
      b1~- ba
      B0.  
      b--a 1z
      a.aab0A
      9B-é- 
      9
      1b999
      19aé-
      .
      -B	~1-A
      -0
       z~.
       é~99-0
       éAé B
       é	.-az
        
       
       




      = -dfi


      .


       
       
        
       é~99-0
       éAé B
       é	.-az
       z~.
      -0
      19aé-
      1b999
      9
      9B-é- 
      a.aab0A
      b~.	
      B0.  
      b1~- ba
      -B	~1-A
      b--a 1z
      bz	0 
      bzB~
      ézaé 
      za 1
      zé~-b~é
      zéz
      = -b




       
       
        
       z~.
       é	.-az
       éAé B
       é~99-0
      -0
      -B	~1-A
      .
      19aé-
      1b999
      9
      9B-é- 
      B0.  
      a.aab0A
      b--a 1z
      b1~- ba
      bz	0 
      bzB~
      b~.	
      za 1
      zéz
      zé~-b~é
      ézaé 
      = -nr
      19aé-
      9B-é- 
      9
      1b999
      b--a 1z

      a.aab0A
        
      -B	~1-A
      zé~-b~é
      .
      -0
      b~.	
       é~99-0
       éAé B


      B0.  
      ézaé 
      bzB~
      zéz
       z~.
      b1~- ba
       
      bz	0 
       
       é	.-az
      za 1

      = -k2




       
       
        
       z~.
       é~99-0
      -0
      .
      19aé-
      1b999
      9
      a.aab0A
      bzB~
      zéz
      zé~-b~é
      b~.	
       é	.-az
      bz	0 
      -B	~1-A
      9B-é- 
      ézaé 
      B0.  
      za 1
      b--a 1z
       éAé B
      b1~- ba
      = -k2n




       
       
        
       z~.
       é	.-az
       éAé B
       é~99-0
      -0
      -B	~1-A
      .
      19aé-
      1b999
      9
      9B-é- 
      B0.  
      a.aab0A
      b1~- ba
      bz	0 
      bzB~
      b~.	
      zéz
      zé~-b~é
      ézaé 
      b--a 1z
      za 1
      = -k1.2,1.3




       
       
      .
      9
        
      b--a 1z
      a.aab0A
      -0
      B0.  
      b1~- ba
      19aé-
      -B	~1-A
      9B-é- 
      za 1
      1b999
      bz	0 
      bzB~
      ézaé 
       z~.
      b~.	
       é	.-az
       éAé B
      zéz
       é~99-0
      zé~-b~é
      = -k2,2r
      b1~- ba
       éAé B
      b--a 1z
      za 1
      B0.  
      9B-é- 
      ézaé 
      -B	~1-A
      bz	0 
       é	.-az
      b~.	




       
       
        
       z~.
       é~99-0
      -0
      .
      19aé-
      1b999
      9
      a.aab0A
      bzB~
      zéz
      zé~-b~é
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1




       
       
        
       z~.
       é~99-0
      -0
      .
      19aé-
      1b999
      9
      a.aab0A
      bzB~
      zéz
      zé~-b~é
      b~.	
       é	.-az
      bz	0 
      -B	~1-A
      9B-é- 
      ézaé 
      B0.  
      za 1
      b--a 1z
       éAé B
      b1~- ba
      = +0.1




       
       
      .
      9
        
      b--a 1z
      a.aab0A
      -0
      B0.  
      b1~- ba
      19aé-
      -B	~1-A
      9B-é- 
      za 1
      1b999
      bz	0 
      bzB~
      ézaé 
       z~.
      b~.	
       é	.-az
       éAé B
      zéz
      zé~-b~é
       é~99-0
      = -M
      -0

      9


       
        
       

      .
      b--a 1z
       é~99-0
      b~.	
      1b999
       éAé B
      9B-é- 
      a.aab0A
      19aé-
      B0.  
      ézaé 
      bzB~
      zéz
       z~.
      b1~- ba
      -B	~1-A
      bz	0 
      zé~-b~é
       é	.-az
      za 1




       
        
      # 2
      = -m



      	0. 0
       0-
       AaB-B
      -0 a 9A
      -zb~z9
      1BB	  
      9 	
      A 
      AA9b~B-
      B A 
      a9 9
      a~z-B
      b Ba é
      z1
      zba
      zé-b1.B
      = -f



      	0. 0
       0-
       AaB-B
      -0 a 9A
      -zb~z9
      1BB	  
      9 	
      A 
      a9 9
      AA9b~B-
      a~z-B
      B A 
      b Ba é
      z1
      zba
      zé-b1.B
      = -d



      	0. 0
       0-
       AaB-B
      -0 a 9A
      1BB	  
      9 	
      A 
      AA9b~B-
      B A 
      a9 9
      a~z-B
      b Ba é
      z1
      zba
      -zb~z9
      zé-b1.B
      = -i



       0-
       AaB-B
      -0 a 9A
      -zb~z9
      	0. 0
      1BB	  
      9 	
      A 
      AA9b~B-
      B A 
      a9 9
      a~z-B
      b Ba é
      zé-b1.B
      z1
      zba
      = -r
      zé-b1.B
      zba
      z1
      b Ba é
      a~z-B
      a9 9
      B A 
      AA9b~B-
      A 
      9 	
      1BB	  
      -zb~z9
      -0 a 9A
       AaB-B
       0-
      	0. 0



      = -n
      AA9b~B-
      zba
      -0 a 9A
      a9 9
      B A 

      A 

      zé-b1.B
      -zb~z9
      a~z-B
       0-

      	0. 0
      z1
       AaB-B
      b Ba é
      1BB	  
      9 	
      = -g
      AA9b~B-
      zba
      -0 a 9A
      a9 9
      B A 

      A 

      zé-b1.B
      -zb~z9
      a~z-B
       0-

      	0. 0
      z1
       AaB-B
      b Ba é
      1BB	  
      9 	
      = -u

      	0. 0
       0-
       AaB-B
      -0 a 9A
      -zb~z9
      1BB	  
      9 	
      A 
      AA9b~B-
      B A 
      a9 9
      a~z-B
      b Ba é
      z1
      zba
      zé-b1.B
      = -fu

      	0. 0
       0-
       AaB-B
      -0 a 9A
      -zb~z9
      1BB	  
      9 	
      A 
      a9 9
      AA9b~B-
      a~z-B
      B A 
      b Ba é
      z1
      zba
      zé-b1.B
      = -fr
      zé-b1.B
      zba
      z1
      b Ba é
      B A 
      a~z-B
      AA9b~B-
      a9 9
      A 
      9 	
      1BB	  
      -zb~z9
      -0 a 9A
       AaB-B
       0-
      	0. 0



      = -dfi



       0-
       AaB-B
      	0. 0
      -0 a 9A
      1BB	  
      9 	
      A 
      a9 9
      AA9b~B-
      a~z-B
      B A 
      b Ba é
      z1
      zé-b1.B
      zba
      -zb~z9
      = -b



      	0. 0
       0-
       AaB-B
      -0 a 9A
      -zb~z9
      1BB	  
      9 	
      A 
      AA9b~B-
      B A 
      a9 9
      a~z-B
      b Ba é
      z1
      zba
      zé-b1.B
      = -nr
      9 	
      1BB	  
      zba
      -0 a 9A
      a9 9
      B A 

      A 

      zé-b1.B
      -zb~z9
      a~z-B

      	0. 0
      z1
       AaB-B
      b Ba é
      AA9b~B-
       0-
      = -k2



       0-
       AaB-B
      -zb~z9
      AA9b~B-
      a~z-B
      z1
      zba
      zé-b1.B
      1BB	  
      A 
      9 	
      	0. 0
      a9 9
      B A 
      b Ba é
      -0 a 9A
      = -k2n



      	0. 0
       0-
       AaB-B
      -0 a 9A
      -zb~z9
      1BB	  
      9 	
      A 
      AA9b~B-
      B A 
      a~z-B
      b Ba é
      z1
      zba
      zé-b1.B
      a9 9
      = -k1.2,1.3



      A 
      9 	
      B A 
      b Ba é
      -0 a 9A
       0-
      	0. 0
      z1
      a9 9
      AA9b~B-
       AaB-B
      1BB	  
      zba
      -zb~z9
      a~z-B
      zé-b1.B
      = -k2,2r
      -0 a 9A
      b Ba é
      B A 
      a9 9
      	0. 0
      9 	
      A 
      1BB	  



       0-
       AaB-B
      -zb~z9
      AA9b~B-
      a~z-B
      z1
      zba
      zé-b1.B
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1



       0-
       AaB-B
      -zb~z9
      AA9b~B-
      a~z-B
      z1
      zba
      zé-b1.B
      1BB	  
      A 
      9 	
      	0. 0
      a9 9
      B A 
      b Ba é
      -0 a 9A
      = +0.1



      A 
      9 	
      B A 
      b Ba é
      -0 a 9A
       0-
      	0. 0
      z1
      a9 9
      AA9b~B-
       AaB-B
      1BB	  
      zba
      -zb~z9
      a~z-B
      zé-b1.B
      = -M
      9 	

      z1
       0-
      B A 

      A 

      1BB	  
      zé-b1.B
      -zb~z9
      a~z-B
      zba
      -0 a 9A
      	0. 0
      a9 9
       AaB-B
      b Ba é
      AA9b~B-




      	0. 0
       0-
      # 3
      = -m


       0
      .z~b 
      1
      aa - -a
      z B999~
      zB.a1
      é~1~
      = -f


       0
      .z~b 
      1
      aa - -a
      é~1~
      z B999~
      zB.a1
      = -d


       0
      1
      aa - -a
      z B999~
      zB.a1
      .z~b 
      é~1~
      = -i


       0
      .z~b 
      1
      aa - -a
      z B999~
      zB.a1
      é~1~
      = -r
      é~1~
      zB.a1
      z B999~
      aa - -a
      1
      .z~b 
       0


      = -n
      .z~b 
      z B999~
       0

      é~1~

      aa - -a
      zB.a1
      1
      = -g
      .z~b 
      z B999~
       0

      é~1~

      aa - -a
      zB.a1
      1
      = -u

       0
      .z~b 
      1
      aa - -a
      z B999~
      zB.a1
      é~1~
      = -fu

       0
      .z~b 
      1
      aa - -a
      é~1~
      z B999~
      zB.a1
      = -fr
      zB.a1
      z B999~
      é~1~
      aa - -a
      1
      .z~b 
       0


      = -dfi


       0
      1
      é~1~
      aa - -a
      z B999~
      .z~b 
      zB.a1
      = -b


       0
      .z~b 
      1
      aa - -a
      z B999~
      zB.a1
      é~1~
      = -nr
      1
      .z~b 
      z B999~
       0

      é~1~

      aa - -a
      zB.a1
      = -k2


       0
      1
      zB.a1
      é~1~
      .z~b 
      aa - -a
      z B999~
      = -k2n


       0
      .z~b 
      1
      aa - -a
      z B999~
      zB.a1
      é~1~
      = -k1.2,1.3


      1
      z B999~
       0
      zB.a1
      aa - -a
      .z~b 
      é~1~
      = -k2,2r
      z B999~
      aa - -a
      .z~b 


       0
      1
      zB.a1
      é~1~
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1


       0
      1
      zB.a1
      é~1~
      .z~b 
      aa - -a
      z B999~
      = +0.1


      1
      z B999~
       0
      zB.a1
      aa - -a
      .z~b 
      é~1~
      = -M
      1
       0


      .z~b 
      z B999~
      é~1~
      aa - -a
      zB.a1


       0

       0
      .z~b 
      # 4
      = -m






       
        a
       .
       0	B A
       B	a
       z-
      -A-~ .
      .éz 9
      0AA0AA 
      1  ézB
      1 0~
      1z91z
      9
      9-0 9A
      A10z- B
      Az.
      B	 é0
      B1z0
      Bza
      a0 é~B
      a1é az
      aAa9b A
      b
      bz -~b~
      z- 0
      z9~
      ~
      ~	zA 
      ~ 90 z 
      ~éa.
      é 0a 
      é AB.	b
      ézéB09B
      = -f






       
        a
       .
       0	B A
       B	a
       z-
      -A-~ .
      .éz 9
      0AA0AA 
      1  ézB
      1 0~
      1z91z
      9
      9-0 9A
      a0 é~B
      A10z- B
      a1é az
      aAa9b A
      Az.
      b
      B	 é0
      B1z0
      bz -~b~
      Bza
      é 0a 
      é AB.	b
      ézéB09B
      z- 0
      z9~
      ~
      ~	zA 
      ~ 90 z 
      ~éa.
      = -d




      ~


      ~	zA 
       
       .
        a
       0	B A
      ~ 90 z 
       B	a
       z-
      0AA0AA 
      1  ézB
      1 0~
      1z91z
      9
      9-0 9A
      -A-~ .
      A10z- B
      Az.
      B	 é0
      B1z0
      Bza
      a0 é~B
      a1é az
      aAa9b A
      b
      bz -~b~
      z- 0
      z9~
      é 0a 
      é AB.	b
      ~éa.
      .éz 9
      ézéB09B
      = -i






       
        a
       .
       0	B A
      é 0a 
      é AB.	b
       B	a
       z-
      -A-~ .
      .éz 9
      0AA0AA 
      1  ézB
      1 0~
      1z91z
      9
      9-0 9A
      A10z- B
      Az.
      B	 é0
      B1z0
      Bza
      a0 é~B
      a1é az
      aAa9b A
      b
      bz -~b~
      z- 0
      z9~
      ézéB09B
      ~
      ~ 90 z 
      ~éa.
      ~	zA 
      = -r
      ézéB09B
      é AB.	b
      é 0a 
      ~éa.
      ~ 90 z 
      ~	zA 
      ~
      z9~
      z- 0
      bz -~b~
      b
      aAa9b A
      a1é az
      a0 é~B
      Bza
      B1z0
      B	 é0
      Az.
      A10z- B
      9-0 9A
      9
      1z91z
      1 0~
      1  ézB
      0AA0AA 
      .éz 9
      -A-~ .
       z-
       B	a
       0	B A
       .
        a
       






      = -n
      z- 0
       .
      0AA0AA 
       B	a
        a
      Bza
      b


      B	 é0
      B1z0

      A10z- B
      a0 é~B
      ~
       0	B A
      z9~
      .éz 9
      ~	zA 

      é 0a 
      -A-~ .
      a1é az
      ~éa.
      bz -~b~

      ~ 90 z 
      ézéB09B
       z-
      Az.
      aAa9b A
      é AB.	b
       

      1z91z
      1  ézB
      1 0~
      9
      9-0 9A
      = -g
      z- 0
       .
      0AA0AA 
       B	a
        a
      Bza
      b


      B	 é0
      B1z0

      A10z- B
      a0 é~B
      ~
       0	B A
      z9~
      .éz 9
      ~	zA 

      é 0a 
      -A-~ .
      a1é az
      ~éa.
      bz -~b~

      ~ 90 z 
      ézéB09B
       z-
      Az.
      aAa9b A
      é AB.	b
       

      1z91z
      1  ézB
      1 0~
      9
      9-0 9A
      = -u

       
        a
       .
       0	B A
       B	a
       z-
      -A-~ .
      .éz 9
      0AA0AA 
      1  ézB
      1 0~
      1z91z
      9
      9-0 9A
      A10z- B
      Az.
      B	 é0
      B1z0
      Bza
      a0 é~B
      a1é az
      aAa9b A
      b
      bz -~b~
      z- 0
      z9~
      ~
      ~	zA 
      ~ 90 z 
      ~éa.
      é 0a 
      é AB.	b
      ézéB09B
      = -fu

       
        a
       .
       0	B A
       B	a
       z-
      -A-~ .
      .éz 9
      0AA0AA 
      1  ézB
      1 0~
      1z91z
      9
      9-0 9A
      a0 é~B
      A10z- B
      a1é az
      aAa9b A
      Az.
      b
      B	 é0
      B1z0
      bz -~b~
      Bza
      é 0a 
      é AB.	b
      ézéB09B
      z- 0
      z9~
      ~
      ~	zA 
      ~ 90 z 
      ~éa.
      = -fr
      ~éa.
      ~ 90 z 
      ~	zA 
      ~
      z9~
      z- 0
      ézéB09B
      é AB.	b
      é 0a 
      Bza
      bz -~b~
      B1z0
      B	 é0
      b
      Az.
      aAa9b A
      a1é az
      A10z- B
      a0 é~B
      9-0 9A
      9
      1z91z
      1 0~
      1  ézB
      0AA0AA 
      .éz 9
      -A-~ .
       z-
       B	a
       0	B A
       .
        a
       






      = -dfi





      ~

       .
       
        a
      é 0a 
       0	B A
      ~ 90 z 
      é AB.	b
       B	a
       z-
      0AA0AA 
      1  ézB
      1 0~
      1z91z
      9
      9-0 9A
      ~éa.
      -A-~ .
      a0 é~B
      a1é az
      A10z- B
      aAa9b A
      Az.
      b
      B	 é0
      B1z0
      bz -~b~
      Bza
      z- 0
      .éz 9
      z9~
      ~	zA 
      ézéB09B
      = -b






       
        a
       .
       0	B A
       B	a
       z-
      -A-~ .
      .éz 9
      0AA0AA 
      1  ézB
      1 0~
      1z91z
      9
      9-0 9A
      A10z- B
      Az.
      B	 é0
      B1z0
      Bza
      a0 é~B
      a1é az
      aAa9b A
      b
      bz -~b~
      z- 0
      z9~
      ~
      ~	zA 
      ~ 90 z 
      ~éa.
      é 0a 
      é AB.	b
      ézéB09B
      = -nr
      9
      9-0 9A
      1z91z
      1 0~
      1  ézB
      z- 0
       .
      b


      B	 é0
      B1z0

      0AA0AA 
      a0 é~B
      ~
       0	B A
      z9~
      .éz 9
       B	a

      é 0a 
      -A-~ .
      a1é az
        a
      bz -~b~

      ~ 90 z 
      ézéB09B
       z-
      Az.
      aAa9b A
      é AB.	b
       

      Bza
      A10z- B
      ~	zA 
      ~éa.
      = -k2






       
        a
       .
       z-
      1z91z
      9
      Az.
      B1z0
      Bza
      b
      z9~
      ~
      ~éa.
      ézéB09B
      B	 é0
       0	B A
       B	a
      ~	zA 
      0AA0AA 
      1  ézB
      bz -~b~
      -A-~ .
      z- 0
      é 0a 
      1 0~
      .éz 9
      ~ 90 z 
      9-0 9A
      aAa9b A
      é AB.	b
      A10z- B
      a1é az
      a0 é~B
      = -k2n






       
        a
       .
       0	B A
       B	a
       z-
      -A-~ .
      0AA0AA 
      1  ézB
      1 0~
      1z91z
      9
      A10z- B
      Az.
      B	 é0
      B1z0
      Bza
      a0 é~B
      a1é az
      aAa9b A
      b
      bz -~b~
      z- 0
      z9~
      ~
      ~	zA 
      ~éa.
      é 0a 
      é AB.	b
      ézéB09B
      .éz 9
      9-0 9A
      ~ 90 z 
      = -k1.2,1.3






       
      9
      b
      ~
      B	 é0
      ~	zA 
      1  ézB
      1 0~
      é 0a 
      ~ 90 z 
      é AB.	b
        a
      z- 0
      9-0 9A
       .
       0	B A
      a0 é~B
      A10z- B
      B1z0
      a1é az
      z9~
      -A-~ .
      0AA0AA 
      aAa9b A
       B	a
      bz -~b~
       z-
      Az.
      1z91z
      Bza
      ézéB09B
      ~éa.
      .éz 9
      = -k2,2r
      a0 é~B
      a1é az
      A10z- B
      é AB.	b
      aAa9b A
      9-0 9A
      ~ 90 z 
      .éz 9
      1 0~
      é 0a 
      z- 0
      -A-~ .
      bz -~b~
      1  ézB
      0AA0AA 
      ~	zA 
       B	a
       0	B A
      B	 é0






       
        a
       .
       z-
      1z91z
      9
      Az.
      B1z0
      Bza
      b
      z9~
      ~
      ~éa.
      ézéB09B
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1






       
        a
       .
       z-
      1z91z
      9
      Az.
      B1z0
      Bza
      b
      z9~
      ~
      ~éa.
      ézéB09B
      B	 é0
       0	B A
       B	a
      ~	zA 
      0AA0AA 
      1  ézB
      bz -~b~
      -A-~ .
      z- 0
      é 0a 
      1 0~
      .éz 9
      ~ 90 z 
      9-0 9A
      aAa9b A
      é AB.	b
      A10z- B
      a1é az
      a0 é~B
      = +0.1






       
      9
      b
      ~
      B	 é0
      ~	zA 
      1  ézB
      é 0a 
      1 0~
      ~ 90 z 
      é AB.	b
        a
      z- 0
      9-0 9A
       .
       0	B A
      a0 é~B
      A10z- B
      B1z0
      a1é az
      z9~
      -A-~ .
      0AA0AA 
      aAa9b A
       B	a
      bz -~b~
       z-
      Az.
      1z91z
      Bza
      ézéB09B
      ~éa.
      .éz 9
      = -M
      ~
       .

       B	a
        a
      9
      b



       z-

       

      z- 0
      0AA0AA 
       0	B A
      z9~
      .éz 9
      9-0 9A
      B	 é0
      é 0a 
      -A-~ .
      a1é az
      1 0~
      bz -~b~
      B1z0
      ~ 90 z 
      ézéB09B
      1z91z
      Az.
      aAa9b A
      é AB.	b
      a0 é~B
      Bza
      1  ézB
      A10z- B
      ~	zA 
      ~éa.




       
        a
      # 5
      = -m




      	
      		 é
       A
      -ba
      -b~0B9
      0
      1 -0
      1é.~z
      9b	0
      A
      A
      A00Aa..
      Aa
      Aéz9 
      B 0	-z
      a
      aAé~ ~ 
      az0zb9-
      bbb
      bé
      bé0
      zB9	
      ~bbA0a
      éb
      é~-
      = -f




      	
      		 é
       A
      -ba
      -b~0B9
      0
      1 -0
      1é.~z
      9b	0
      A
      a
      A
      A00Aa..
      Aa
      aAé~ ~ 
      Aéz9 
      az0zb9-
      B 0	-z
      bbb
      bé
      bé0
      éb
      é~-
      zB9	
      ~bbA0a
      = -d




      	
      		 é
       A
      0
      1 -0
      1é.~z
      9b	0
      A
      A
      A00Aa..
      Aa
      Aéz9 
      B 0	-z
      a
      aAé~ ~ 
      az0zb9-
      -b~0B9
      -ba
      ~bbA0a
      bbb
      bé
      bé0
      zB9	
      é~-
      éb
      = -i




      	
      		 é
       A
      -ba
      -b~0B9
      0
      1 -0
      1é.~z
      9b	0
      A
      A
      A00Aa..
      Aa
      Aéz9 
      B 0	-z
      a
      aAé~ ~ 
      az0zb9-
      bé
      éb
      bé0
      bbb
      zB9	
      é~-
      ~bbA0a
      = -r
      é~-
      éb
      ~bbA0a
      zB9	
      bé0
      bé
      bbb
      az0zb9-
      aAé~ ~ 
      a
      B 0	-z
      Aéz9 
      Aa
      A00Aa..
      A
      A
      9b	0
      1é.~z
      1 -0
      0
      -b~0B9
      -ba
       A
      		 é
      	




      = -n
      bbb
      aAé~ ~ 
       A
      Aéz9 
      Aa

      	
      A00Aa..
      az0zb9-
      B 0	-z
      ~bbA0a
      0
      é~-
      bé
      zB9	
      a

      -ba
      bé0
      éb
      A

      A
      		 é

      -b~0B9
      1é.~z
      1 -0
      9b	0
      = -g
      bbb
      aAé~ ~ 
       A
      Aéz9 
      Aa

      	
      A00Aa..
      az0zb9-
      B 0	-z
      ~bbA0a
      0
      é~-
      bé
      zB9	
      a

      -ba
      bé0
      éb
      A

      A
      		 é

      -b~0B9
      1é.~z
      1 -0
      9b	0
      = -u

      	
      		 é
       A
      -ba
      -b~0B9
      0
      1 -0
      1é.~z
      9b	0
      A
      A00Aa..
      Aa
      Aéz9 
      B 0	-z
      a
      aAé~ ~ 
      az0zb9-
      bbb
      bé
      bé0
      zB9	
      ~bbA0a
      éb
      é~-
      = -fu

      	
      		 é
       A
      -ba
      -b~0B9
      0
      1 -0
      1é.~z
      9b	0
      A
      A00Aa..
      Aa
      aAé~ ~ 
      Aéz9 
      az0zb9-
      B 0	-z
      bbb
      bé
      bé0
      éb
      é~-
      zB9	
      ~bbA0a
      = -fr
      ~bbA0a
      zB9	
      é~-
      éb
      bé0
      bé
      bbb
      B 0	-z
      az0zb9-
      Aéz9 
      aAé~ ~ 
      Aa
      A00Aa..
      A
      A
      a
      9b	0
      1é.~z
      1 -0
      0
      -b~0B9
      -ba
       A
      		 é
      	




      = -dfi
      é~-

      	



      		 é
       A
      0
      1 -0
      1é.~z
      9b	0
      A
      a
      A
      A00Aa..
      Aa
      aAé~ ~ 
      az0zb9-
      Aéz9 
      bé
      éb
      B 0	-z
      bé0
      -b~0B9
      -ba
      ~bbA0a
      bbb
      zB9	
      = -b




      	
      		 é
       A
      -ba
      -b~0B9
      0
      1 -0
      1é.~z
      9b	0
      A
      A
      A00Aa..
      Aa
      Aéz9 
      B 0	-z
      a
      aAé~ ~ 
      az0zb9-
      bbb
      bé
      bé0
      zB9	
      ~bbA0a
      éb
      é~-
      = -nr
      9b	0
      1é.~z
      1 -0
      bbb
      Aéz9 
      Aa

      	
      A00Aa..
      aAé~ ~ 
      B 0	-z
      ~bbA0a
       A
      é~-
      bé
      zB9	
      a

      -ba
      bé0
      éb
      A

      A

      -b~0B9
      az0zb9-
      0
      		 é
      = -k2




      	
      		 é
       A
      -ba
      -b~0B9
      0
      1é.~z
      A
      A
      A00Aa..
      Aa
      a
      az0zb9-
      bbb
      bé
      bé0
      ~bbA0a
      éb
      é~-
      zB9	
      9b	0
      Aéz9 
      1 -0
      B 0	-z
      aAé~ ~ 
      = -k2n




      	
      		 é
       A
      -ba
      -b~0B9
      0
      1 -0
      1é.~z
      9b	0
      A
      A
      A00Aa..
      Aa
      Aéz9 
      B 0	-z
      a
      aAé~ ~ 
      az0zb9-
      bbb
      bé
      bé0
      zB9	
      ~bbA0a
      éb
      é~-
      = -k1.2,1.3




      	
      0
      A
      A
      a
      		 é
      1 -0
      B 0	-z
      A00Aa..
       A
      aAé~ ~ 
      zB9	
      Aa
      éb
      9b	0
      -ba
      bbb
      ~bbA0a
      -b~0B9
      az0zb9-
      é~-
      bé
      1é.~z
      bé0
      Aéz9 
      = -k2,2r
      aAé~ ~ 
      B 0	-z
      1 -0
      Aéz9 
      9b	0
      zB9	




      	
      		 é
       A
      -ba
      -b~0B9
      0
      1é.~z
      A
      A
      A00Aa..
      Aa
      a
      az0zb9-
      bbb
      bé
      bé0
      ~bbA0a
      éb
      é~-
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1




      	
      		 é
       A
      -ba
      -b~0B9
      0
      1é.~z
      A
      A
      A00Aa..
      Aa
      a
      az0zb9-
      bbb
      bé
      bé0
      ~bbA0a
      éb
      é~-
      zB9	
      9b	0
      Aéz9 
      1 -0
      B 0	-z
      aAé~ ~ 
      = +0.1




      	
      0
      A
      A
      a
      		 é
      1 -0
      B 0	-z
      A00Aa..
       A
      aAé~ ~ 
      zB9	
      Aa
      éb
      9b	0
      -ba
      bbb
      ~bbA0a
      -b~0B9
      az0zb9-
      é~-
      bé
      1é.~z
      bé0
      Aéz9 
      = -M
      a

       A
      éb
      Aa

      	
      A

      A

      0
      		 é
      bé
      bbb
      zB9	
      aAé~ ~ 
      Aéz9 
      -ba
      bé0
      A00Aa..
      9b	0
      B 0	-z
      ~bbA0a
      1 -0
      1é.~z
      -b~0B9
      az0zb9-
      é~-




      	
      		 é
      # 6
      = -m


      	 
      	~
      -
      00Ba	b
      1~
      99é-  
      9A9é
      A-	A
      A-AA
      A9
      Aé  - 
      B
      bba
      b~0
      ~-
      ~ézA 
      é z
      = -f


      	 
      	~
      -
      00Ba	b
      1~
      99é-  
      9A9é
      A-	A
      A-AA
      A9
      Aé  - 
      B
      bba
      b~0
      é z
      ~-
      ~ézA 
      = -d

      ~-
      -

      	~
      	 
      00Ba	b
      1~
      99é-  
      9A9é
      A-	A
      A9
      A-AA
      Aé  - 
      B
      b~0
      bba
      é z
      ~ézA 
      = -i


      	 
      é z
      -
      00Ba	b
      1~
      99é-  
      9A9é
      Aé  - 
      A-	A
      A-AA
      A9
      B
      bba
      b~0
      	~
      ~-
      ~ézA 
      = -r
      é z
      ~ézA 
      ~-
      b~0
      bba
      B
      Aé  - 
      A9
      A-AA
      A-	A
      9A9é
      99é-  
      1~
      00Ba	b
      -
      	~
      	 


      = -n
      A-	A
      A9
      A-AA
      	 
      Aé  - 
      ~ézA 


      bba
      ~-
      é z
      	~
      00Ba	b
      -
      b~0
      B
      1~
      9A9é
      99é-  
      = -g
      A-	A
      A9
      A-AA
      	 
      Aé  - 
      ~ézA 


      bba
      ~-
      é z
      	~
      00Ba	b
      -
      b~0
      B
      1~
      9A9é
      99é-  
      = -u

      	 
      	~
      -
      00Ba	b
      1~
      99é-  
      9A9é
      A-	A
      A-AA
      A9
      Aé  - 
      B
      bba
      b~0
      ~-
      ~ézA 
      é z
      = -fu

      	 
      	~
      -
      00Ba	b
      1~
      99é-  
      9A9é
      A-	A
      A-AA
      A9
      Aé  - 
      B
      bba
      b~0
      é z
      ~-
      ~ézA 
      = -fr
      ~ézA 
      ~-
      é z
      b~0
      bba
      B
      Aé  - 
      A9
      A-AA
      A-	A
      9A9é
      99é-  
      1~
      00Ba	b
      -
      	~
      	 


      = -dfi
      	~
      ~-


      -
      	 
      é z
      00Ba	b
      1~
      99é-  
      9A9é
      Aé  - 
      A9
      A-	A
      A-AA
      B
      b~0
      bba
      ~ézA 
      = -b


      	 
      	~
      -
      00Ba	b
      1~
      99é-  
      9A9é
      A-	A
      A-AA
      A9
      Aé  - 
      B
      bba
      b~0
      ~-
      ~ézA 
      é z
      = -nr
      99é-  
      9A9é
      1~
      A-AA
      	 
      Aé  - 
      ~ézA 


      bba
      ~-
      é z
      	~
      -
      b~0
      B
      A-	A
      A9
      00Ba	b
      = -k2


      	 
      	~
      -
      1~
      9A9é
      A-AA
      A9
      B
      bba
      b~0
      ~-
      A-	A
      00Ba	b
      ~ézA 
      99é-  
      Aé  - 
      é z
      = -k2n


      	 
      	~
      -
      00Ba	b
      1~
      99é-  
      9A9é
      A-	A
      A-AA
      A9
      Aé  - 
      B
      bba
      b~0
      ~-
      ~ézA 
      é z
      = -k1.2,1.3


      -
      B
      	 
      é z
      ~-
      A-	A
      A-AA
      00Ba	b
      A9
      99é-  
      9A9é
      bba
      	~
      1~
      b~0
      Aé  - 
      ~ézA 
      = -k2,2r
      é z
      Aé  - 
      99é-  
      ~ézA 
      00Ba	b
      A-	A


      	 
      	~
      -
      1~
      9A9é
      A-AA
      A9
      B
      bba
      b~0
      ~-
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1


      	 
      	~
      -
      1~
      9A9é
      A-AA
      A9
      B
      bba
      b~0
      ~-
      A-	A
      00Ba	b
      ~ézA 
      99é-  
      Aé  - 
      é z
      = +0.1


      -
      B
      	 
      é z
      ~-
      A-	A
      A-AA
      00Ba	b
      A9
      99é-  
      9A9é
      bba
      	~
      1~
      b~0
      Aé  - 
      ~ézA 
      = -M
      1~
      é z
      	~
      	 
      -
      B


      A9
      ~-
      9A9é
      A-AA
      Aé  - 
      99é-  
      ~ézA 
      b~0
      bba
      A-	A
      00Ba	b


      	 

      	 
      	~
      # 7
      = -m

      .
      1
      1--B
      1Aa01
      9-~B
      BAAz.~
      BBB ~0
      éBé	.9
      = -f

      .
      1
      1--B
      1Aa01
      9-~B
      BAAz.~
      BBB ~0
      éBé	.9
      = -d
      .

      1
      1Aa01
      1--B
      9-~B
      BAAz.~
      BBB ~0
      éBé	.9
      = -i

      .
      1
      1--B
      1Aa01
      9-~B
      éBé	.9
      BAAz.~
      BBB ~0
      = -r
      éBé	.9
      BBB ~0
      BAAz.~
      9-~B
      1Aa01
      1--B
      1
      .

      = -n
      .
      BAAz.~
      éBé	.9
      BBB ~0

      1
      1--B
      1Aa01
      9-~B
      = -g
      .
      BAAz.~
      éBé	.9
      BBB ~0

      1
      1--B
      1Aa01
      9-~B
      = -u

      .
      1
      1--B
      1Aa01
      9-~B
      BAAz.~
      BBB ~0
      éBé	.9
      = -fu

      .
      1
      1--B
      1Aa01
      9-~B
      BAAz.~
      BBB ~0
      éBé	.9
      = -fr
      éBé	.9
      BBB ~0
      BAAz.~
      9-~B
      1Aa01
      1--B
      1
      .

      = -dfi
      .

      1
      1Aa01
      1--B
      9-~B
      éBé	.9
      BAAz.~
      BBB ~0
      = -b

      .
      1
      1--B
      1Aa01
      9-~B
      BAAz.~
      BBB ~0
      éBé	.9
      = -nr
      9-~B
      1
      1--B
      1Aa01
      .
      BAAz.~
      éBé	.9
      BBB ~0

      = -k2

      .
      1
      1--B
      1Aa01
      9-~B
      BAAz.~
      éBé	.9
      BBB ~0
      = -k2n

      .
      1
      1--B
      1Aa01
      9-~B
      BAAz.~
      BBB ~0
      éBé	.9
      = -k1.2,1.3

      .
      1
      1--B
      9-~B
      BAAz.~
      1Aa01
      BBB ~0
      éBé	.9
      = -k2,2r
      BBB ~0
      éBé	.9

      .
      1
      1--B
      1Aa01
      9-~B
      BAAz.~
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1

      .
      1
      1--B
      1Aa01
      9-~B
      BAAz.~
      éBé	.9
      BBB ~0
      = +0.1

      .
      1
      1--B
      9-~B
      BAAz.~
      1Aa01
      BBB ~0
      éBé	.9
      = -M
      .
      1

      BAAz.~
      1--B
      9-~B
      éBé	.9
      BBB ~0
      1Aa01

      .
      1

      .
      1
      # 8
      = -m





      	
      	 -b~~B
      	A9. z
       ~	bB.
      -A0azz
      -b-
      . 	
      ..A1aa 
      .bbébb 
      0 	9é
      01Bé
      0AA	ab 
      0b
      9a~- Az
      9éA 
      A	aBa
      A.~11aA
      B	910~b
      a 1ba
      abaéa
      azb9
      b ~z1 
      b.éAB1
      b0.é
      bB -b
      bé
      z
      z
      z
      zaB
      ~	  9 0
      ~a ~ A1
      é
      é.-0
      = -f





      	
      	 -b~~B
      	A9. z
       ~	bB.
      -A0azz
      -b-
      . 	
      ..A1aa 
      .bbébb 
      0 	9é
      01Bé
      0AA	ab 
      0b
      9a~- Az
      9éA 
      A	aBa
      a 1ba
      A.~11aA
      abaéa
      azb9
      B	910~b
      b ~z1 
      b.éAB1
      b0.é
      bB -b
      bé
      é
      é.-0
      z
      z
      z
      zaB
      ~	  9 0
      ~a ~ A1
      = -d





      	
      ~	  9 0
      	 -b~~B
      	A9. z
      . 	
       ~	bB.
      0 	9é
      01Bé
      0AA	ab 
      0b
      9a~- Az
      9éA 
      A	aBa
      -A0azz
      A.~11aA
      ..A1aa 
      B	910~b
      ~a ~ A1
      a 1ba
      abaéa
      azb9
      -b-
      b ~z1 
      b0.é
      bB -b
      .bbébb 
      bé
      b.éAB1
      z
      z
      z
      zaB
      é
      é.-0
      = -i


      	



      é
      	 -b~~B
       ~	bB.
      -A0azz
      -b-
      . 	
      é.-0
      ..A1aa 
      .bbébb 
      0 	9é
      01Bé
      0AA	ab 
      0b
      9éA 
      9a~- Az
      A.~11aA
      	A9. z
      A	aBa
      B	910~b
      a 1ba
      abaéa
      azb9
      bé
      b ~z1 
      b.éAB1
      b0.é
      bB -b
      z
      z
      z
      zaB
      ~	  9 0
      ~a ~ A1
      = -r
      é.-0
      é
      ~a ~ A1
      ~	  9 0
      zaB
      z
      z
      z
      bé
      bB -b
      b0.é
      b.éAB1
      b ~z1 
      azb9
      abaéa
      a 1ba
      B	910~b
      A.~11aA
      A	aBa
      9éA 
      9a~- Az
      0b
      0AA	ab 
      01Bé
      0 	9é
      .bbébb 
      ..A1aa 
      . 	
      -b-
      -A0azz
       ~	bB.
      	A9. z
      	 -b~~B
      	





      = -n

      ~	  9 0
      .bbébb 


      0AA	ab 
      0b
      -b-
      A	aBa
      	A9. z
      . 	
      b ~z1 
      b.éAB1
      A.~11aA
      a 1ba
      abaéa

      bB -b

      z
      é
      z
      zaB
      ..A1aa 
       ~	bB.
      -A0azz
      azb9
      z
      ~a ~ A1
      bé
      é.-0
      0 	9é
      	 -b~~B
      b0.é
      B	910~b
      	
      01Bé
      9a~- Az
      9éA 
      = -g

      ~	  9 0
      .bbébb 


      0AA	ab 
      0b
      -b-
      A	aBa
      	A9. z
      . 	
      b ~z1 
      b.éAB1
      A.~11aA
      a 1ba
      abaéa

      bB -b

      z
      é
      z
      zaB
      ..A1aa 
       ~	bB.
      -A0azz
      azb9
      z
      ~a ~ A1
      bé
      é.-0
      0 	9é
      	 -b~~B
      b0.é
      B	910~b
      	
      01Bé
      9a~- Az
      9éA 
      = -u

      	
      	 -b~~B
      	A9. z
       ~	bB.
      -A0azz
      -b-
      . 	
      ..A1aa 
      .bbébb 
      0 	9é
      01Bé
      0AA	ab 
      0b
      9a~- Az
      9éA 
      A	aBa
      A.~11aA
      B	910~b
      a 1ba
      abaéa
      azb9
      b ~z1 
      b.éAB1
      b0.é
      bB -b
      bé
      z
      zaB
      ~	  9 0
      ~a ~ A1
      é
      é.-0
      = -fu

      	
      	 -b~~B
      	A9. z
       ~	bB.
      -A0azz
      -b-
      . 	
      ..A1aa 
      .bbébb 
      0 	9é
      01Bé
      0AA	ab 
      0b
      9a~- Az
      9éA 
      A	aBa
      a 1ba
      A.~11aA
      abaéa
      azb9
      B	910~b
      b ~z1 
      b.éAB1
      b0.é
      bB -b
      bé
      é
      é.-0
      z
      zaB
      ~	  9 0
      ~a ~ A1
      = -fr
      ~a ~ A1
      ~	  9 0
      zaB
      z
      z
      z
      é.-0
      é
      bé
      bB -b
      b0.é
      b.éAB1
      b ~z1 
      B	910~b
      azb9
      abaéa
      A.~11aA
      a 1ba
      A	aBa
      9éA 
      9a~- Az
      0b
      0AA	ab 
      01Bé
      0 	9é
      .bbébb 
      ..A1aa 
      . 	
      -b-
      -A0azz
       ~	bB.
      	A9. z
      	 -b~~B
      	





      = -dfi

      	




      é
      . 	
      ~	  9 0
       ~	bB.
      	 -b~~B
      é.-0
      0 	9é
      01Bé
      0AA	ab 
      0b
      9éA 
      9a~- Az
      ~a ~ A1
      a 1ba
      -A0azz
      A.~11aA
      ..A1aa 
      	A9. z
      A	aBa
      abaéa
      azb9
      -b-
      bé
      b ~z1 
      b0.é
      B	910~b
      b.éAB1
      bB -b
      .bbébb 
      z
      z
      z
      zaB
      = -b





      	
      	 -b~~B
      	A9. z
       ~	bB.
      -A0azz
      -b-
      . 	
      ..A1aa 
      .bbébb 
      0 	9é
      01Bé
      0AA	ab 
      0b
      9a~- Az
      9éA 
      A	aBa
      A.~11aA
      B	910~b
      a 1ba
      abaéa
      azb9
      b ~z1 
      b.éAB1
      b0.é
      bB -b
      bé
      z
      z
      z
      zaB
      ~	  9 0
      ~a ~ A1
      é
      é.-0
      = -nr
      9a~- Az
      9éA 
      01Bé



      0AA	ab 
      0b
      -b-
      A	aBa
      	A9. z
      . 	
      b ~z1 
      b.éAB1
      A.~11aA
      a 1ba
      abaéa

      bB -b
      ~	  9 0
      z
      é
      z
      zaB
      ..A1aa 
       ~	bB.
      .bbébb 
      azb9
      z
      ~a ~ A1
      bé
      é.-0
      0 	9é
      	 -b~~B
      b0.é
      B	910~b
      	

      -A0azz
      = -k2





      	
      	 -b~~B
      -A0azz
      -b-
      01Bé
      0b
      A.~11aA
      abaéa
      azb9
      b.éAB1
      b0.é
      bé
      z
      z
      z
      zaB
      é
      é.-0
      ~	  9 0
      B	910~b
      A	aBa
      0AA	ab 
       ~	bB.
      ..A1aa 
      .bbébb 
      9éA 
      . 	
      0 	9é
      bB -b
      a 1ba
      9a~- Az
      	A9. z
      ~a ~ A1
      b ~z1 
      = -k2n





      	
      	 -b~~B
      	A9. z
       ~	bB.
      -A0azz
      -b-
      . 	
      ..A1aa 
      .bbébb 
      01Bé
      0AA	ab 
      0b
      9a~- Az
      9éA 
      A	aBa
      A.~11aA
      abaéa
      azb9
      b ~z1 
      b.éAB1
      b0.é
      bB -b
      bé
      z
      z
      z
      zaB
      ~a ~ A1
      é
      é.-0
      a 1ba
      0 	9é
      ~	  9 0
      B	910~b
      = -k1.2,1.3





      	
      z
      z
      z
      é
      ~	  9 0
      B	910~b
      A	aBa
      . 	
      0 	9é
      	 -b~~B
      a 1ba
      b ~z1 
      é.-0
      ..A1aa 
      A.~11aA
      b.éAB1
      b0.é
      01Bé
      -A0azz
      	A9. z
      0AA	ab 
      bB -b
      ~a ~ A1
      zaB
      9a~- Az
      0b
      -b-
      abaéa
      .bbébb 
      azb9
       ~	bB.
      bé
      9éA 
      = -k2,2r
      b ~z1 
      ~a ~ A1
      	A9. z
      9a~- Az
      a 1ba
      bB -b
      0 	9é
      . 	
      ..A1aa 
      .bbébb 
      9éA 
       ~	bB.
      0AA	ab 
      A	aBa
      B	910~b
      ~	  9 0





      	
      	 -b~~B
      -A0azz
      -b-
      01Bé
      0b
      A.~11aA
      abaéa
      azb9
      b.éAB1
      b0.é
      bé
      z
      z
      z
      zaB
      é
      é.-0
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1





      	
      	 -b~~B
      -A0azz
      -b-
      01Bé
      0b
      A.~11aA
      abaéa
      azb9
      b.éAB1
      b0.é
      bé
      z
      z
      z
      zaB
      é
      é.-0
      ~	  9 0
      B	910~b
      A	aBa
      0AA	ab 
       ~	bB.
      ..A1aa 
      .bbébb 
      9éA 
      . 	
      0 	9é
      bB -b
      a 1ba
      9a~- Az
      	A9. z
      ~a ~ A1
      b ~z1 
      = +0.1





      	
      z
      z
      z
      é
      ~	  9 0
      B	910~b
      A	aBa
      . 	
      0 	9é
      	 -b~~B
      a 1ba
      b ~z1 
      é.-0
      ..A1aa 
      A.~11aA
      b.éAB1
      b0.é
      01Bé
      -A0azz
      	A9. z
      0AA	ab 
      bB -b
      ~a ~ A1
      zaB
      9a~- Az
      0b
      -b-
      abaéa
      .bbébb 
      azb9
       ~	bB.
      bé
      9éA 
      = -M


      z


      é
      0b
      z
      z
      bé
      . 	
      	

      ~	  9 0
      A.~11aA
      a 1ba
      abaéa
      .bbébb 
      bB -b
      9a~- Az
      0AA	ab 
      -b-
      A	aBa
      zaB
      ..A1aa 
       ~	bB.
      9éA 
      azb9
      	A9. z
      ~a ~ A1
      b ~z1 
      é.-0
      0 	9é
      	 -b~~B
      b0.é
      B	910~b
      b.éAB1
      -A0azz
      01Bé




      	
      	 -b~~B
      # 9
      = -m



        ~bb
       z
      -
      - -Bb 
      .	9z.ab
      .0.	b.b
      .A	B.9z
      .~
      .~ab
      1
      1b  B
      9
      90b
      A
      A	~Abz
      A0
      Ab
      A~0Aé
      B-~9
      B.zb
      a az
      bA 1.
      bz-. -
      bé.- é-
      z9
      é	.
      = -f



        ~bb
       z
      -
      - -Bb 
      .	9z.ab
      .0.	b.b
      .A	B.9z
      .~
      .~ab
      1
      1b  B
      9
      90b
      A
      A	~Abz
      a az
      A0
      Ab
      A~0Aé
      B-~9
      B.zb
      bA 1.
      bé.- é-
      bz-. -
      é	.
      z9
      = -d

      -


      .~
      .	9z.ab
        ~bb
      - -Bb 
       z
      .0.	b.b
      1
      1b  B
      9
      90b
      A
      A	~Abz
      .A	B.9z
      A0
      A~0Aé
      Ab
      B-~9
      B.zb
      a az
      .~ab
      bA 1.
      bz-. -
      bé.- é-
      z9
      é	.
      = -i



        ~bb
       z
      -
      - -Bb 
      é	.
      .0.	b.b
      .	9z.ab
      .A	B.9z
      .~
      .~ab
      1
      1b  B
      9
      90b
      A
      A0
      Ab
      A~0Aé
      A	~Abz
      B-~9
      B.zb
      a az
      bé.- é-
      bA 1.
      bz-. -
      z9
      = -r
      é	.
      z9
      bé.- é-
      bz-. -
      bA 1.
      a az
      B.zb
      B-~9
      A~0Aé
      Ab
      A0
      A	~Abz
      A
      90b
      9
      1b  B
      1
      .~ab
      .~
      .A	B.9z
      .0.	b.b
      .	9z.ab
      - -Bb 
      -
       z
        ~bb



      = -n
      bé.- é-
      bz-. -
      bA 1.
      B.zb
        ~bb


      Ab
      A
      z9
      A~0Aé
      A	~Abz
      A0
      - -Bb 
       z
      .0.	b.b
      a az
      B-~9
      é	.
      .~
      .A	B.9z
      -
      .	9z.ab
      .~ab

      1b  B
      1
      9
      90b
      = -g
      bé.- é-
      bz-. -
      bA 1.
      B.zb
        ~bb


      Ab
      A
      z9
      A~0Aé
      A	~Abz
      A0
      - -Bb 
       z
      .0.	b.b
      a az
      B-~9
      é	.
      .~
      .A	B.9z
      -
      .	9z.ab
      .~ab

      1b  B
      1
      9
      90b
      = -u

        ~bb
       z
      -
      - -Bb 
      .	9z.ab
      .0.	b.b
      .A	B.9z
      .~
      .~ab
      1
      1b  B
      9
      90b
      A
      A	~Abz
      A0
      Ab
      A~0Aé
      B-~9
      B.zb
      a az
      bA 1.
      bz-. -
      bé.- é-
      z9
      é	.
      = -fu

        ~bb
       z
      -
      - -Bb 
      .	9z.ab
      .0.	b.b
      .A	B.9z
      .~
      .~ab
      1
      1b  B
      9
      90b
      A
      A	~Abz
      a az
      A0
      Ab
      A~0Aé
      B-~9
      B.zb
      bA 1.
      bé.- é-
      bz-. -
      é	.
      z9
      = -fr
      z9
      é	.
      bz-. -
      bé.- é-
      bA 1.
      B.zb
      B-~9
      A~0Aé
      Ab
      A0
      a az
      A	~Abz
      A
      90b
      9
      1b  B
      1
      .~ab
      .~
      .A	B.9z
      .0.	b.b
      .	9z.ab
      - -Bb 
      -
       z
        ~bb



      = -dfi


      é	.
      -
      .~

        ~bb
      - -Bb 
       z
      .0.	b.b
      1
      1b  B
      9
      90b
      .	9z.ab
      A
      a az
      A0
      A~0Aé
      A	~Abz
      .~ab
      Ab
      .A	B.9z
      bé.- é-
      B-~9
      bA 1.
      bz-. -
      B.zb
      z9
      = -b



        ~bb
       z
      -
      - -Bb 
      .	9z.ab
      .0.	b.b
      .A	B.9z
      .~
      .~ab
      1
      1b  B
      9
      90b
      A
      A	~Abz
      A0
      Ab
      A~0Aé
      B-~9
      B.zb
      a az
      bA 1.
      bz-. -
      bé.- é-
      z9
      é	.
      = -nr
      90b
      9
      1b  B
      1
      bé.- é-
        ~bb


      Ab
      A
      bz-. -
      A~0Aé
      A	~Abz
      A0
      - -Bb 
       z
      .0.	b.b
      a az
      B-~9
      bA 1.
      .~
      .A	B.9z
      B.zb
      .	9z.ab
      .~ab

      z9
      é	.
      -
      = -k2



        ~bb
       z
      -
      .~
      .~ab
      1
      9
      90b
      A
      A0
      Ab
      A~0Aé
      B-~9
      B.zb
      z9
      é	.
      .	9z.ab
      .A	B.9z
      .0.	b.b
      A	~Abz
      1b  B
      bz-. -
      - -Bb 
      bA 1.
      a az
      bé.- é-
      = -k2n



        ~bb
       z
      -
      - -Bb 
      .0.	b.b
      .A	B.9z
      .~
      .~ab
      1
      1b  B
      9
      90b
      A
      A	~Abz
      A0
      Ab
      A~0Aé
      B-~9
      B.zb
      a az
      bz-. -
      bé.- é-
      z9
      é	.
      bA 1.
      .	9z.ab
      = -k1.2,1.3



      -
      1
      9
      A
      é	.
      .	9z.ab
      A	~Abz
      - -Bb 
      a az
        ~bb
      B-~9
      B.zb
      A0
      .0.	b.b
      90b
      z9
      .A	B.9z
      bA 1.
      Ab
      1b  B
       z
      bz-. -
      .~
      A~0Aé
      .~ab
      bé.- é-
      = -k2,2r
      bé.- é-
      a az
      bA 1.
      - -Bb 
      bz-. -
      1b  B
      A	~Abz
      .0.	b.b
      .A	B.9z
      .	9z.ab
      é	.



        ~bb
       z
      -
      .~
      .~ab
      1
      9
      90b
      A
      A0
      Ab
      A~0Aé
      B-~9
      B.zb
      z9
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1



        ~bb
       z
      -
      .~
      .~ab
      1
      9
      90b
      A
      A0
      Ab
      A~0Aé
      B-~9
      B.zb
      z9
      é	.
      .	9z.ab
      .A	B.9z
      .0.	b.b
      A	~Abz
      1b  B
      bz-. -
      - -Bb 
      bA 1.
      a az
      bé.- é-
      = +0.1



      -
      1
      9
      A
      é	.
      .	9z.ab
      A	~Abz
      - -Bb 
      a az
        ~bb
      B-~9
      B.zb
      A0
      .0.	b.b
      90b
      z9
      .A	B.9z
      bA 1.
      Ab
      1b  B
       z
      bz-. -
      .~
      A~0Aé
      .~ab
      bé.- é-
      = -M
       z
      .~
      1

      z9


      Ab
      A
      é	.
      -
      9
      A0
      bé.- é-
      - -Bb 
      bz-. -
      .0.	b.b
      a az
      B-~9
      1b  B
      bA 1.
      .A	B.9z
      B.zb
      .	9z.ab
      .~ab
        ~bb
      90b
      A~0Aé
      A	~Abz




        ~bb
       z
      # 10
      = -m


        b	A
       ~ 0
      -
      --	.
      -z
      .01B
      0
      110-  
      1éz1
      A B.
      B 
      Ba11	a
      b~
      bé aBA
      zB
      é
      ébAB
      = -f


        b	A
       ~ 0
      -
      --	.
      -z
      .01B
      0
      110-  
      1éz1
      A B.
      B 
      Ba11	a
      bé aBA
      b~
      é
      ébAB
      zB
      = -d

      -

      --	.
       ~ 0
        b	A
      0
      .01B
      110-  
      1éz1
      A B.
      B 
      Ba11	a
      b~
      bé aBA
      -z
      zB
      é
      ébAB
      = -i

      é

        b	A
       ~ 0
      -
      --	.
      -z
      .01B
      0
      110-  
      1éz1
      A B.
      B 
      Ba11	a
      bé aBA
      ébAB
      b~
      zB
      = -r
      ébAB
      é
      zB
      bé aBA
      b~
      Ba11	a
      B 
      A B.
      1éz1
      110-  
      0
      .01B
      -z
      --	.
      -
       ~ 0
        b	A


      = -n
       ~ 0
      -
      bé aBA
      -z
        b	A

      zB
      é
      Ba11	a
      0
      --	.
      b~

      A B.
      B 
      ébAB
      .01B
      1éz1
      110-  
      = -g
       ~ 0
      -
      bé aBA
      -z
        b	A

      zB
      é
      Ba11	a
      0
      --	.
      b~

      A B.
      B 
      ébAB
      .01B
      1éz1
      110-  
      = -u

        b	A
       ~ 0
      -
      --	.
      -z
      .01B
      0
      110-  
      1éz1
      A B.
      B 
      Ba11	a
      b~
      bé aBA
      zB
      é
      ébAB
      = -fu

        b	A
       ~ 0
      -
      --	.
      -z
      .01B
      0
      110-  
      1éz1
      A B.
      B 
      Ba11	a
      bé aBA
      b~
      é
      ébAB
      zB
      = -fr
      zB
      ébAB
      é
      b~
      bé aBA
      Ba11	a
      B 
      A B.
      1éz1
      110-  
      0
      .01B
      -z
      --	.
      -
       ~ 0
        b	A


      = -dfi
      é
      -
      --	.


       ~ 0
        b	A
      0
      .01B
      110-  
      1éz1
      A B.
      b~
      B 
      bé aBA
      Ba11	a
      ébAB
      -z
      zB
      = -b


        b	A
       ~ 0
      -
      --	.
      -z
      .01B
      0
      110-  
      1éz1
      A B.
      B 
      Ba11	a
      b~
      bé aBA
      zB
      é
      ébAB
      = -nr
      110-  
      1éz1
      .01B
      -
      -z
        b	A

      zB
      é
      Ba11	a
      0
      --	.
      b~
      bé aBA
      A B.
      ébAB
       ~ 0

      B 
      = -k2


      -
      -z
      .01B
      0
      1éz1
      b~
      zB
      é
      ébAB
      --	.
        b	A
      Ba11	a
      B 
      110-  
       ~ 0
      A B.
      bé aBA
      = -k2n


        b	A
       ~ 0
      -
      --	.
      -z
      .01B
      0
      110-  
      1éz1
      A B.
      B 
      Ba11	a
      b~
      bé aBA
      zB
      é
      ébAB
      = -k1.2,1.3


      -
      0
      é
      B 
      A B.
        b	A
      --	.
      .01B
      110-  
      zB
      Ba11	a
      ébAB
      -z
      b~
       ~ 0
      bé aBA
      1éz1
      = -k2,2r
      bé aBA
      A B.
       ~ 0
      110-  
      B 
      Ba11	a
        b	A
      --	.


      -
      -z
      .01B
      0
      1éz1
      b~
      zB
      é
      ébAB
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1


      -
      -z
      .01B
      0
      1éz1
      b~
      zB
      é
      ébAB
      --	.
        b	A
      Ba11	a
      B 
      110-  
       ~ 0
      A B.
      bé aBA
      = +0.1


      -
      0
      é
      B 
      A B.
        b	A
      --	.
      .01B
      110-  
      zB
      Ba11	a
      ébAB
      -z
      b~
       ~ 0
      bé aBA
      1éz1
      = -M
      b~
      -
       ~ 0
      -z
        b	A

      zB
      é

      0
      B 
      110-  
      bé aBA
      .01B
      A B.
      1éz1
      ébAB
      Ba11	a
      --	.


        b	A

        b	A
       ~ 0
      # 11
      = -m
      	 z
      .1B 1b
      .1aAAé1
      .Aa.	-
      Aé	a9 
      B9-Bé0
      zb9
      zza 
      zé~zz
      = -f
      	 z
      .1aAAé1
      .1B 1b
      .Aa.	-
      Aé	a9 
      B9-Bé0
      zb9
      zé~zz
      zza 
      = -d
      	 z
      .1B 1b
      .1aAAé1
      .Aa.	-
      Aé	a9 
      B9-Bé0
      zb9
      zza 
      zé~zz
      = -i
      	 z
      .1B 1b
      .1aAAé1
      .Aa.	-
      Aé	a9 
      B9-Bé0
      zb9
      zza 
      zé~zz
      = -r
      zé~zz
      zza 
      zb9
      B9-Bé0
      Aé	a9 
      .Aa.	-
      .1aAAé1
      .1B 1b
      	 z
      = -n
      .Aa.	-
      zb9
      B9-Bé0
      zé~zz
      	 z
      Aé	a9 
      zza 
      .1aAAé1
      .1B 1b
      = -g
      .Aa.	-
      zb9
      B9-Bé0
      zé~zz
      	 z
      Aé	a9 
      zza 
      .1aAAé1
      .1B 1b
      = -u
      	 z
      .1B 1b
      .1aAAé1
      .Aa.	-
      Aé	a9 
      B9-Bé0
      zb9
      zza 
      zé~zz
      = -fu
      	 z
      .1aAAé1
      .1B 1b
      .Aa.	-
      Aé	a9 
      B9-Bé0
      zb9
      zé~zz
      zza 
      = -fr
      zza 
      zé~zz
      zb9
      B9-Bé0
      Aé	a9 
      .Aa.	-
      .1B 1b
      .1aAAé1
      	 z
      = -dfi
      	 z
      .1aAAé1
      .1B 1b
      .Aa.	-
      Aé	a9 
      B9-Bé0
      zb9
      zza 
      zé~zz
      = -b
      	 z
      .1B 1b
      .1aAAé1
      .Aa.	-
      Aé	a9 
      B9-Bé0
      zb9
      zza 
      zé~zz
      = -nr
      .1aAAé1
      .1B 1b
      .Aa.	-
      zb9
      B9-Bé0
      zé~zz
      	 z
      Aé	a9 
      zza 
      = -k2
      	 z
      .1aAAé1
      B9-Bé0
      zb9
      zé~zz
      .Aa.	-
      Aé	a9 
      zza 
      .1B 1b
      = -k2n
      	 z
      .1aAAé1
      .Aa.	-
      Aé	a9 
      B9-Bé0
      zb9
      zza 
      zé~zz
      .1B 1b
      = -k1.2,1.3
      	 z
      .1B 1b
      .1aAAé1
      B9-Bé0
      .Aa.	-
      zb9
      zza 
      Aé	a9 
      zé~zz
      = -k2,2r
      .1B 1b
      zza 
      Aé	a9 
      .Aa.	-
      	 z
      .1aAAé1
      B9-Bé0
      zb9
      zé~zz
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1
      	 z
      .1aAAé1
      B9-Bé0
      zb9
      zé~zz
      .Aa.	-
      Aé	a9 
      zza 
      .1B 1b
      = +0.1
      	 z
      .1B 1b
      .1aAAé1
      B9-Bé0
      .Aa.	-
      zb9
      zza 
      Aé	a9 
      zé~zz
      = -M
      	 z
      .Aa.	-
      zb9
      B9-Bé0
      zé~zz
      .1aAAé1
      .1B 1b
      Aé	a9 
      zza 
      	 z
      .1B 1b
      .1aAAé1
      	 z
      .1aAAé1
      .1B 1b
      # 12
      = -m





      	a AA
      	b1	
        9 	
       ..z~	
       9 B
       A 0
       a
       z. 9b-
      -1.
      .
      .
      .A
      00
      00Aé9z-
      1	
      9 
      A .é
      A-z9-
      A9-	0~
      A~
      b
      b-éa z
      bazA1
      bézA~
      z
      z
      z91
      zBA 
      zé Ab
      ~
      é-aA9
      é9B-
      éz1~a0
      é~0-.z
      = -f





      	a AA
      	b1	
        9 	
       ..z~	
       9 B
       a
       A 0
       z. 9b-
      -1.
      .
      .
      .A
      00
      00Aé9z-
      1	
      9 
      A .é
      A-z9-
      A9-	0~
      A~
      b
      b-éa z
      bazA1
      bézA~
      é-aA9
      é9B-
      éz1~a0
      é~0-.z
      z
      z
      z91
      zBA 
      zé Ab
      ~
      = -d
      .

      .


      ~


      	a AA
      	b1	
        9 	
       9 B
       A 0
       a
       ..z~	
       z. 9b-
      00
      00Aé9z-
      -1.
      1	
      9 
      A~
      .A
      A .é
      A9-	0~
      A-z9-
      b
      bazA1
      b-éa z
      bézA~
      z
      z
      z91
      zBA 
      zé Ab
      é~0-.z
      é9B-
      é-aA9
      éz1~a0
      = -i





        9 	
       ..z~	
       9 B
       A 0
       a
       z. 9b-
      -1.
      é-aA9
      .
      .
      .A
      00
      00Aé9z-
      1	
      9 
      é9B-
      A .é
      A-z9-
      A9-	0~
      A~
      	a AA
      b
      b-éa z
      	b1	
      bazA1
      bézA~
      z
      z
      zé Ab
      éz1~a0
      z91
      zBA 
      ~
      é~0-.z
      = -r
      é~0-.z
      éz1~a0
      é9B-
      é-aA9
      ~
      zé Ab
      zBA 
      z91
      z
      z
      bézA~
      bazA1
      b-éa z
      b
      A~
      A9-	0~
      A-z9-
      A .é
      9 
      1	
      00Aé9z-
      00
      .A
      .
      .
      -1.
       z. 9b-
       a
       A 0
       9 B
       ..z~	
        9 	
      	b1	
      	a AA





      = -n
      -1.
      zé Ab
      A9-	0~
       a
      .
      b
      A~
      zBA 
      00Aé9z-
      ~
      é-aA9
      A .é
      é9B-

      	b1	
      bazA1
      A-z9-
      z
       A 0

      	a AA
      z91
      .



      é~0-.z
      z
       z. 9b-
      00
      bézA~
      b-éa z
      éz1~a0
       ..z~	
      .A
      1	
       9 B
      9 
        9 	
      = -g
      -1.
      zé Ab
      A9-	0~
       a
      .
      b
      A~
      zBA 
      00Aé9z-
      ~
      é-aA9
      A .é
      é9B-

      	b1	
      bazA1
      A-z9-
      z
       A 0

      	a AA
      z91
      .



      é~0-.z
      z
       z. 9b-
      00
      bézA~
      b-éa z
      éz1~a0
       ..z~	
      .A
      1	
       9 B
      9 
        9 	
      = -u

      	a AA
      	b1	
        9 	
       ..z~	
       9 B
       A 0
       a
       z. 9b-
      -1.
      .
      .A
      00
      00Aé9z-
      1	
      9 
      A .é
      A-z9-
      A9-	0~
      A~
      b
      b-éa z
      bazA1
      bézA~
      z
      z91
      zBA 
      zé Ab
      ~
      é-aA9
      é9B-
      éz1~a0
      é~0-.z
      = -fu

      	a AA
      	b1	
        9 	
       ..z~	
       9 B
       a
       A 0
       z. 9b-
      -1.
      .
      .A
      00
      00Aé9z-
      1	
      9 
      A .é
      A-z9-
      A9-	0~
      A~
      b
      b-éa z
      bazA1
      bézA~
      é-aA9
      é9B-
      éz1~a0
      é~0-.z
      z
      z91
      zBA 
      zé Ab
      ~
      = -fr
      ~
      zé Ab
      zBA 
      z91
      z
      z
      é~0-.z
      éz1~a0
      é9B-
      é-aA9
      bézA~
      bazA1
      b-éa z
      b
      A~
      A9-	0~
      A-z9-
      A .é
      9 
      1	
      00Aé9z-
      00
      .A
      .
      .
      -1.
       z. 9b-
       A 0
       a
       9 B
       ..z~	
        9 	
      	b1	
      	a AA





      = -dfi
      ~
      .




      .

        9 	
       9 B
       a
       A 0
       ..z~	
       z. 9b-
      00
      00Aé9z-
      é~0-.z
      -1.
      1	
      9 
      é9B-
      .A
      A~
      A .é
      	a AA
      A9-	0~
      é-aA9
      A-z9-
      b
      	b1	
      b-éa z
      bazA1
      bézA~
      z
      z
      zé Ab
      éz1~a0
      z91
      zBA 
      = -b





      	a AA
      	b1	
        9 	
       ..z~	
       9 B
       A 0
       a
       z. 9b-
      -1.
      .
      .
      .A
      00
      00Aé9z-
      1	
      9 
      A .é
      A-z9-
      A9-	0~
      A~
      b
      b-éa z
      bazA1
      bézA~
      z
      z
      z91
      zBA 
      zé Ab
      ~
      é-aA9
      é9B-
      éz1~a0
      é~0-.z
      = -nr
      9 
       9 B
        9 	
      1	
      zé Ab
      00
      b
      A~
      zBA 
      00Aé9z-
      ~
      é-aA9
      A .é
      é9B-

      	b1	
      bazA1
      A-z9-
      z
       A 0

      	a AA
      z91
      .


       a
      é~0-.z
      z
       z. 9b-
      bézA~
      b-éa z
      éz1~a0
       ..z~	
      .A
      A9-	0~
      .

      -1.
      = -k2





       a
      -1.
      .
      .
      .A
      00
      00Aé9z-
      A-z9-
      A~
      b
      bazA1
      bézA~
      z
      z
      z91
      ~
      é-aA9
      é9B-
      éz1~a0
      é~0-.z
      	b1	
       ..z~	
      1	
      A9-	0~
      9 
      zBA 
        9 	
      A .é
       A 0
       z. 9b-
      	a AA
      zé Ab
       9 B
      b-éa z
      = -k2n





      	a AA
      	b1	
        9 	
       ..z~	
       9 B
       A 0
       a
      -1.
      .
      .
      .A
      00
      00Aé9z-
      1	
      9 
      A .é
      A-z9-
      A9-	0~
      A~
      b
      b-éa z
      bazA1
      bézA~
      z
      z
      z91
      zBA 
      zé Ab
      ~
      é-aA9
      é9B-
      éz1~a0
      é~0-.z
       z. 9b-
      = -k1.2,1.3





      .
      .
      b
      z
      z
      ~
      1	
      9 
      A .é
        9 	
      é-aA9
      A-z9-
      b-éa z
       ..z~	
      00
      00Aé9z-
      -1.
       9 B
      A9-	0~
      z91
      é9B-
      .A
       A 0
      zBA 
       a
      	a AA
      bazA1
      	b1	
       z. 9b-
      éz1~a0
      A~
      é~0-.z
      zé Ab
      bézA~
      = -k2,2r
      b-éa z
       9 B
      zé Ab
      	a AA
       z. 9b-
       A 0
      A .é
        9 	
      9 
      zBA 
      A9-	0~
      	b1	
       ..z~	
      1	





       a
      -1.
      .
      .
      .A
      00
      00Aé9z-
      A-z9-
      A~
      b
      bazA1
      bézA~
      z
      z
      z91
      ~
      é-aA9
      é9B-
      éz1~a0
      é~0-.z
      = -t a
      sort: unknown option: -a
      = -t a -k2
      sort: unknown option: -a
      = +1





       a
      -1.
      .
      .
      .A
      00
      00Aé9z-
      A-z9-
      A~
      b
      bazA1
      bézA~
      z
      z
      z91
      ~
      é-aA9
      é9B-
      éz1~a0
      é~0-.z
      	b1	
       ..z~	
      1	
      A9-	0~
      9 
      zBA 
        9 	
      A .é
       A 0
       z. 9b-
      	a AA
      zé Ab
       9 B
      b-éa z
      = +0.1





      .
      .
      b
      z
      z
      ~
      1	
      9 
      A .é
        9 	
      é-aA9
      A-z9-
      b-éa z
       ..z~	
      00
      00Aé9z-
      -1.
       9 B
      A9-	0~
      z91
      é9B-
      .A
       A 0
      zBA 
       a
      	a AA
      bazA1
      	b1	
       z. 9b-
      éz1~a0
      A~
      é~0-.z
      zé Ab
      bézA~
      = -M
      .
       9 B

       a
      9 
      b
      A~

      1	
      ~
      z
        9 	
      .A

      	b1	
      .

      z
       A 0

      00
      zé Ab
      z91
      -1.
      zBA 
      00Aé9z-
      é-aA9
      é~0-.z
      A .é
       z. 9b-
      é9B-
      bézA~
      b-éa z
      éz1~a0
       ..z~	
      bazA1
      A9-	0~
      A-z9-
      	a AA




      	a AA
      	b1	
      end
      """

  @FOG_RC_RUN_299
  Scenario: rc passes over a variable of /env whose name, cut with its path to 127 bytes, it cannot open
    When rc runs the script
      """
      n=`{awk 'BEGIN { for (i = 0; i < 130; i++) printf "v" }'}
      echo -n long >/env/$n
      ls /env | grep -c vvvvvvvvvv
      rc -c 'echo child ran'
      echo end
      """
    Then it prints
      """
      /tmp/s:2: > can't create: /env/vvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvv: name too long: '...vvvvvvvvvvvvvvvvvvvvvvvvvvvvvvvv'
      """

  @FOG_RC_RUN_300
  Scenario: rc passes over a variable of /env it cannot open
    Given a file server holding "x" with "hidden", on descriptor 3, whose opens of it are refused with "no opening"
    When rc runs the script
      """
      mount -c /fd/3 /env
      rc -c 'echo child ran; echo $#x'
      """
    Then it prints
      """
      child ran
      0
      """

  @FOG_RC_RUN_301
  Scenario: tail of a pipe read in pieces, a last line without its newline, and a line longer than two of its blocks
    When rc runs the script
      """
      mkdir /tmp/tt; cd /tmp/tt
      {echo a; sleep 1; echo -n b; sleep 1; echo c; echo d; echo e} | tail +4
      echo -n 'a
      b' >nn
      tail -1 nn; echo
      tail -2 nn | tr '\x0a' ' '; echo
      tail -r nn | tr '\x0a' ' '; echo
      cat /dev/null | tail -r; echo st $status
      awk 'BEGIN { for(i = 0; i < 70000; i++) printf "%d", i % 10; print "" }' >long
      {echo a; cat long} >lf
      tail -1 lf | cmp /fd/0 long && echo same long
      seq 1 20000 >s
      tail -r s | tail -r | cmp /fd/0 s && echo same reversed
      tail -r s | sed 2q
      """
    Then it prints
      """
      e
      b
      a b
      b a 
      st 
      same long
      same reversed
      20000
      19999
      """

  @FOG_RC_RUN_302
  Scenario: tail counting back through a file whose read gives less than its length is a length error
    Given a file server holding "notes" with "abcdef", on descriptor 3, giving at most 2 bytes a read
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      tail -1 /tmp/fs/notes
      ~ $status 'tail '[0-9]*': length error' && echo length status
      """
    Then it prints
      """
      tail: length error: 
      length status
      """

  @FOG_RC_RUN_303
  Scenario: cmp of a pipe read in pieces, one of them longer than its buffer, counting lines as it goes
    When rc runs the script
      """
      rm -rf /tmp/cp; mkdir /tmp/cp; cd /tmp/cp
      a=aaaaaaaaaaaaaaaa
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      {echo -n x; echo $a} >f
      {echo -n x; sleep 1; echo $a} | cmp /fd/0 f && echo same piped
      {echo -n x; sleep 1; echo $a} | cmp -L f /fd/0 && echo same counted
      echo 'a
      c' >g
      {echo a; sleep 1; echo b} | cmp -L /fd/0 g
      """
    Then it prints
      """
      same piped
      same counted
      /fd/0 g differ: char 3 line 2
      """

  @FOG_RC_RUN_304
  Scenario: cmp names the file whose read failed after its first, the first file
    Given a file server holding "notes" with "abc", on descriptor 3, whose reads after the first fail with "no reading"
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      echo abc >/tmp/abc
      cmp /tmp/fs/notes /tmp/abc
      ~ $status 'cmp '[0-9]*': read error' && echo read error status
      """
    Then it prints
      """
      error on /tmp/fs/notes after 4 bytes
      read error status
      """

  @FOG_RC_RUN_304
  Scenario: cmp names the file whose read failed after its first, the second file
    Given a file server holding "notes" with "abc", on descriptor 3, whose reads after the first fail with "no reading"
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      echo abc >/tmp/abc
      cmp /tmp/abc /tmp/fs/notes
      ~ $status 'cmp '[0-9]*': read error' && echo read error status
      """
    Then it prints
      """
      error on /tmp/fs/notes after 4 bytes
      read error status
      """

  @FOG_RC_RUN_305
  Scenario: comm of lines alike in their first bytes, and of files that end after a common line
    When rc runs the script
      """
      rm -rf /tmp/cm; mkdir /tmp/cm; cd /tmp/cm
      echo 'ab
      ac' >a; echo 'ac
      ad' >b
      comm a b
      echo x >one; echo 'x
      y' >two
      comm one two
      comm two one
      """
    Then it prints
      """
      ab
      		ac
      	ad
      		x
      	y
      		x
      y
      """

  @FOG_RC_RUN_306
  Scenario: strings parts its runs at a no-break space and goes on past a NUL, and uniq skips fields to a line's end
    When rc runs the script
      """
      mkdir /tmp/sg; cd /tmp/sg
      echo abcdefgXhijklmn | tr X '\xa0' >nb
      strings nb
      echo abcdefgYhijklmn | tr Y '\x00' >nul
      xd -c nul
      strings nul
      {echo x; echo -n 'a   '} | uniq -2
      """
    Then it prints
      """
             0: abcdefg
             9: hijklmn
      0000000   a  b  c  d  e  f  g 00  h  i  j  k  l  m  n \n
      0000010 
      0000010 
             0: abcdefg
             8: hijklmn
      x
      """

  @FOG_RC_RUN_307
  Scenario: tr across a rune split between reads, from a range starting at NUL, to strings holding a NUL or starting with a minus
    When rc runs the script
      """
      mkdir /tmp/tr; cd /tmp/tr
      a=aaaaaaaaaaaaaaaa
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      a=$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a$a
      {echo -n é; echo $a$a$a} >ef
      {read -c 1; sleep 1; cat} <ef | tr a b | wc -c
      echo abc | tr '\000-b' x
      echo hello | tr -cs a '\000z' | xd -c
      echo abc | tr ab '-z'
      echo a | tr a '\x01' | tr -d b | xd -c
      """
    Then it prints
      """
        12291
      xxcx0000000   z  z  z  z  z  z
      0000006 
      -zc
      0000000  01 \n
      0000002 
      """

  @FOG_RC_RUN_308
  Scenario: ls -l shows every permission, chmod takes a letter twice, and mv replaces an append-only file, keeps the file it truncates, and moves to and from ..
    When rc runs the script
      """
      mkdir /tmp/lm; cd /tmp/lm
      for(m in 0 1 2 3 4 5 6 7) { touch f$m; chmod $m$m$m f$m }
      ls -l f? | awk '{print $1}'
      mkdir c; touch c/a c/l c/t
      chmod +aa c/a; chmod +ll c/l; chmod +tt c/t
      ls -l c/a c/l | awk '{print $1}'
      cat c | xd -1x | awk '
      function hex(s,  v, i) { v = 0; for(i = 1; i <= length(s); i++) v = 16 * v + index("0123456789abcdef", substr(s, i, 1)) - 1; return v }
      { for(i = 2; i <= NF; i++) b[n++] = $i }
      END {
      	for(p = 0; p < n; p += hex(b[p]) + 256 * hex(b[p + 1]) + 2) {
      		name = ""
      		for(j = 0; j < hex(b[p + 41]); j++) name = name sprintf("%c", hex(b[p + 43 + j]))
      		print name, b[p + 24]
      	}
      }' | sort
      touch ap; chmod +a ap; echo x >ap; echo y >ap; cat ap
      mkdir a b
      echo new >a/x; echo old >b/x; chmod +a b/x
      mv a/x b/x; cat b/x
      echo new >a/y; echo old >b/y
      q=`{ls -q b/y}
      mv a/y b/y; cat b/y
      r=`{ls -q b/y}
      ~ $q(1) $r(1) && echo same file
      mkdir d; cd d; mkdir e
      mv .. x
      mv e ..
      ls /tmp/lm
      """
    Then it prints
      """
      -----------
      ----x--x--x
      ---w--w--w-
      ---wx-wx-wx
      --r--r--r--
      --r-xr-xr-x
      --rw-rw-rw-
      --rwxrwxrwx
      a-rw-rw-rw-
      -lrw-rw-rw-
      a 40
      l 20
      t 04
      x
      y
      new
      new
      same file
      mv: .. is a directory, not copied to ./x
      mv: e is a directory, not copied to ../.
      /tmp/lm/a
      /tmp/lm/ap
      /tmp/lm/b
      /tmp/lm/c
      /tmp/lm/d
      /tmp/lm/f0
      /tmp/lm/f1
      /tmp/lm/f2
      /tmp/lm/f3
      /tmp/lm/f4
      /tmp/lm/f5
      /tmp/lm/f6
      /tmp/lm/f7
      """

  @FOG_RC_RUN_309
  Scenario: grep of files that all match, a class past its limits, classes of runes past ASCII and ranges that touch, overlap or run backwards
    When rc runs the script
      """
      rm -rf /tmp/gp; mkdir /tmp/gp; cd /tmp/gp
      echo a >f; echo a >g; echo b >h
      grep a f g; echo status $status
      grep a f h; echo status $status
      grep -c a f g h; echo status $status
      awk 'BEGIN { printf "["; for(i = 0; i < 16379; i++) printf "a"; print "]" }' >long
      awk 'BEGIN { printf "["; for(i = 0; i < 16378; i++) printf "a"; print "]" }' >shorter
      grep -f long f
      ~ $status 'grep '[0-9]*': class too long' && echo too long status
      grep -f shorter f
      ~ $status 'grep '[0-9]*': class too big' && echo too big status
      echo 'é
      a
      ~' >u
      grep '^[^ -~]$' u
      grep '^[^a]$' u
      grep '^[é-ü]$' u
      grep '^[ -é]$' u
      grep -c '[a-cb-d]' f g h
      grep -c '[a-bc-d]' f g h
      grep -c '[c-a]' f g h
      grep -c '[a-ab-b]' f g h
      grep -c '[^a-bb-c]' f g h u
      grep -c '[^a-ac-c]' f g h u
      grep -c '[^c-a]' f g h u
      grep -c '[ba]' f g h
      grep -c '[aab]' f g h
      grep -c '[aba]' f g h
      grep -c '[ab]' f g h
      echo d >d
      grep -c '[^a-db-c]' d
      grep -c '[^a-cb-d]' d
      grep -c 'a|b|c|d|e|f|g' f h d u
      grep -c '^(a|b|c|d|e|f|g)$' f h d u
      grep -c '[a\' f
      echo ac >ac
      grep '(a|b)c' ac
      grep '^(a|b)c$' ac
      grep 'x|(a|b)c' ac
      grep 'a\' f
      ~ $status 'grep '[0-9]*': no matches' && echo no matches status
      """
    Then it prints
      """
      f:a
      g:a
      status 
      f:a
      status 
      f:1
      g:1
      h:0
      status 
      grep: internal error: class too long
      too long status
      grep: internal error: class too big
      too big status
      é
      é
      ~
      é
      é
      a
      ~
      f:1
      g:1
      h:1
      f:1
      g:1
      h:1
      f:0
      g:0
      h:0
      f:1
      g:1
      h:1
      f:0
      g:0
      h:0
      u:2
      f:0
      g:0
      h:1
      u:2
      f:1
      g:1
      h:1
      u:3
      f:1
      g:1
      h:1
      f:1
      g:1
      h:1
      f:1
      g:1
      h:1
      f:1
      g:1
      h:1
      0
      0
      f:1
      h:1
      d:1
      u:1
      f:1
      h:1
      d:1
      u:1
      grep: [a\: empty pattern
      ac
      ac
      ac
      no matches status
      """

  @FOG_RC_RUN_310
  Scenario: sed again, at the edges of its addresses, blocks, branches, text, files and limits
    When rc runs the script
      """
      rm -rf /tmp/se; mkdir /tmp/se; cd /tmp/se
      seq 1 3 >f; echo abc >g
      fn x { awk 'BEGIN { for (i = 0; i < '$1'; i++) printf "x" }' }
      {echo a; sleep 2; echo b} | sed -u '/./s/^/x/' & sleep 1; echo mid; wait
      {echo a; sleep 2; echo b} | sed -u -n '$p' & sleep 1; echo mid; wait
      sed -n
      ~ $status 'sed '[0-9]*': error' && echo error status
      echo 'aXbYc' | tr XY '\x08\x0d' | sed -n l
      sed -n 'N;N;l' f
      sed -n ';;p' g; sed -n '  ; p' g
      sed '//p' g
      sed -n '/b/p;//p' g; sed -n '/1/,//p' f; sed -n '1;2p' f
      sed -n '/1/{p};/2/{p};/3/{p}' f; sed -n '1{p};p' f
      sed '1a
      text' g
      sed '1,2r g' f
      sed -n '/2/b;p' f; sed -n '2b
      p' f
      echo abbb | sed ':a;s/b/x/;ta'; echo abbb | sed -n ':a;s/b/x/;ta;p'
      sed -n '/1/bx;/2/bx;p;:x' f; sed -n '/1/tx;/2/bx;/3/bx;p;:x' f
      echo old >o; sed 'w o' g; cat o
      sed 's/a/'^`{x 10000}^'/' g | wc -c
      {seq 1 511 | sed 's/.*/p/'; echo '{'; echo '}'} >c512; sed -n -f c512 g | wc -l
      {seq 1 510 | sed 's/.*/p/'; echo '{'; echo '}'} >c511; sed -n -f c511 g | wc -l
      sed -n '$!N;l' f; sed '$d' f; sed -n '2,$p' f; sed -n '/2/,3p' f; sed -n '1,/x/p' f
      sed -n '2,1p' f; sed -n '/1/,1p' f; sed '2!d' f; sed -n '1!G;h;$p' f
      sed 'y/abc/\nxy/' g | sed -n l; sed 'y/a\nb/xyz/' g
      sed 's/b/\
      /' g; sed 's/\(b\)\(c\)/\2\1\2/g' g; sed 's/b*/x/g' g; sed 's/^/>/;s/$/</' g
      sed -n 's/x/y/;t
      p' g
      sed 'i\
      before' g; sed -n 'c\
      changed' g; sed '1c\
      first' f
      x 33000 | sed 's/x/yy/' | wc -c; x 32767 | sed 's/x/yy/' | wc -c; x 32766 | sed 's/x/yy/' | wc -c
      x 32766 | sed 's/x*/&&/' | wc -c
      x 32760 | sed 's/x*/&/' | wc -c
      x 32767 | sed 'h;H;x' | wc -c
      echo end
      """
    Then it prints
      """
      xa
      mid
      xb
      mid
      b
      sed: missing pattern
      error status
      a\bb\rc
      1\n2\n3
      abc
      abc
      sed: First RE may not be null
      abc
      abc
      1
      2
      3
      1
      2
      sed: };/2/{p};/3/{p} command garbled: /1/{p};/2/{p};/3/{p}
      sed: };p command garbled: 1{p};p
      sed: a command garbled: 1a
      sed: Only one address allowed: 1,2r g
      1
      3
      1
      3
      axxx
      axxx
      3
      1
      abc
      old
      abc
      sed: s command garbled: s/a/xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx      0
      sed: Too many commands: {
            0
          510
      1\n2
      3
      1
      2
      2
      3
      2
      3
      1
      2
      3
      2
      1
      2
      3
      2
      1

      xy
      xzc
      a
      c
      abc
      xaxxc
      >abc<
      abc
      before
      abc
      first
      2
      3
      sed: Output line too long
            0
      sed: Output line too long
            0
        32768
      sed: Output line too long
            0
        32761
        32770
      end
      """

  @FOG_RC_RUN_311
  Scenario: sed exits "error" when its w commands want more files than it keeps
    Given 9front's sed faults printing its count of files, so this runs on Fog alone
    When rc runs the script
      """
      cd /tmp
      awk 'BEGIN { for (i = 1; i <= 121; i++) print "w o" i }' >w121
      echo abc | sed -f w121 >[2]/dev/null
      ~ $status 'sed '[0-9]*': error' && echo error status
      """
    Then it prints
      """
      error status
      """

  @FOG_RC_RUN_312
  Scenario: sed's w to standard output, ranges ended by the last expression, blanks and NULs in its program, lines at its buffer's end, blocks and labels branched to twice
    When rc runs the script
      """
      rm -rf /tmp/se; mkdir /tmp/se; cd /tmp/se
      seq 1 3 >f; echo abc >g
      sed -n 'w ' g
      {echo 1; echo x; echo 1; echo y; echo z} >ry; sed -n '/1/,//p' ry
      sed -n '1 p' g
      echo 'pYx' | tr Y '\x00' >pf; echo p >>pf; sed -n -f pf g
      echo '#\Y' | tr Y '\x00' >pf2; echo p >>pf2; sed -n -f pf2 g
      sed -n 'p

      #c
      p' g
      awk 'BEGIN { for (i = 0; i < 32768; i++) printf " "; print "p" }' >longp; sed -n -f longp g
      awk 'BEGIN { for (i = 0; i < 32767; i++) printf " "; print "p" }' >longp1; sed -n -f longp1 g
      awk 'BEGIN { for (i = 0; i < 32768; i++) printf " "; print "\\p" }' >longq; sed -n -f longq g
      sed -n '/1/{p
      }
      /2/{p
      p
      }
      /3/{p
      }' f
      sed -n '/1/bx
      /2/bx
      p
      :x
      p' f
      sed -n '2bx
      /3/bx
      p
      :x
      =' f
      """
    Then it prints
      """
      abc
      1
      x
      1
      abc
      abc
      abc
      abc
      abc
      abc
      abc
      abc
      sed: Unrecognized command:                                                                                                                                                                                                                                     1
      2
      2
      3
      1
      2
      3
      3
      1
      1
      2
      3
      """

  @FOG_RC_RUN_313
  Scenario: sed exits with what a failed read of its input or its program file says
    Given a file server holding "notes" with "p", on descriptor 3, whose reads fail with "no reading"
    When rc runs the script
      """
      mkdir /tmp/fs
      mount /fd/3 /tmp/fs
      cd /tmp/fs
      sed p notes
      ~ $status 'sed '[0-9]*': read error: no reading' && echo read error status
      sed -f notes /dev/null
      ~ $status 'sed '[0-9]*': read error: no reading' && echo read error status
      """
    Then it prints
      """
      sed: read error: no reading
      read error status
      sed: read error: no reading
      read error status
      """

  @FOG_RC_RUN_314
  Scenario: sed a third time, at the edges of its file names, text, expressions, substitutions, ranges and input
    When rc runs the script
      """
      rm -rf /tmp/se; mkdir /tmp/se; cd /tmp/se
      seq 1 3 >f; seq 1 5 >f5; echo abc >g
      fn x { awk 'BEGIN { for (i = 0; i < '$1'; i++) printf "x" }' }
      sed -n '/1/{p
      } p' f
      sed 's/a/b/wfile' g
      sed 's/abc' g
      echo 's/a\Yb/x/' | tr Y '\x00' >pr; sed -f pr g
      sed '/(/p' g; sed 's/*/x/' g
      sed 's/'^`{x 513}^'/y/' g
      seq 1 20 | sed -n '9p;19p'
      sed -n 'w  sp' g; cat sp
      sed -n 'w a\ b' g; cat 'a b'
      sed -n 'w c\' g; ls
      sed 'a\
         indented' g
      sed 'a\
      text\' g
      {echo '1{'; echo 'a\'; x 9999; echo; echo '}'} >t3; sed -f t3 g | wc -c
      sed '1a\
      first
      1a\
      second' g
      sed 'y/ab/xyz/' g
      echo abc | sed 's/x*/-/g'; echo abc | sed 's/c*$/X/g'; echo abc | sed 's/$/X/g'
      sed 's/a/\:/' g
      sed 's/\(x\)*a/[\1]/' g; sed 's/\(a\)/<\1>/' g; sed 's/\(\)a/<\1>/' g
      x 32760 | sed 's/$/12345678/' | wc -c; x 32760 | sed 's/$/1234567/' | wc -c
      x 16384 | sed 's/.*/&&/' | wc -c; x 16383 | sed 's/.*/&&/' | wc -c
      {echo; echo a} | sed '$!N;P;D'
      seq 1 3 | sed '$!N;P;D;p'
      sed '1a\
      txt
      n' f
      sed '1a\
      txt
      N' f
      sed '1a\
      txt
      q' f
      sed '2,4c\
      gone' f5
      {echo a; echo; echo b} | sed 'n;s/^/X/'
      echo 'aYb' | tr Y '\x00' | sed p
      {echo a; echo 'Yb' | tr Y '\x00'} | sed -n '$p'
      echo -n x >nn; sed -n '$p' nn; sed -n '$p' f nn
      x 32767 | sed p | wc -c; x 32768 | sed p | wc -c; x 32769 | sed p | wc -c
      """
    Then it prints
      """
      1
      1
      2
      3
      sed: s command garbled: s/a/b/wfile
      sed: Too much text: s/abc
      xbc
      sed: r.e.-using command garbled: /(/p
      sed: r.e.-using command garbled: s/*/x/
      sed: Too much text: s/xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx9
      19
      abc
      abc
      'a b'
      f
      f5
      g
      pr
      sp
      abc
      indented
      abc
        10004
      abc
      first
      second
      sed: y command garbled: y/ab/xyz/
      -a-b-c
      abX
      abcX
      :bc
      abc
      abc
      abc
      sed: Output line too long
            0
        32768
      sed: Output line too long
            0
        32767

      a
      1
      2
      3
      1
      txt
      2
      3
      txt
      1
      2
      1
      txt
      1
      gone
      5
      a
      X
      b
      ab
      ab
      b
      x
      x
        65536
        65538
        65538
      """

  @FOG_RC_RUN_315
  Scenario: sed's file names with blanks and newlines, text at its limit, a global substitution past a shorter line, back references, and a branch into a label followed by t
    When rc runs the script
      """
      rm -rf /tmp/se; mkdir /tmp/se; cd /tmp/se
      seq 1 3 >f; echo abc >g
      fn x { awk 'BEGIN { for (i = 0; i < '$1'; i++) printf "x" }' }
      sed -n 'w x y' g; ls x*
      sed -n 'w n\
         m' g
      {echo '1{'; echo 'a\'; x 10000; echo; echo '}'} >t4; sed -f t4 g | wc -c
      {echo abcdef; echo abc} | sed 's/x*/-/g'
      sed 's/(x)*a/[\1]/' g; sed 's/(a)/<\1>/' g; echo bc | sed 's/(a*)b/<\1>/'
      sed -n '/1/bx
      p
      :x
      s/1/one/
      ty
      p
      :y
      =' f
      """
    Then it prints
      """
      'x y'
      sed: Cannot create n
      m
      sed: Too much text: a\
      xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx      0
      -a-b-c-d-e-f
      -a-b-c
      sed: Invalid back reference \1
      <a>bc
      <>c
      1
      2
      2
      2
      3
      3
      3
      """

  @FOG_RC_RUN_316
  Scenario: sed shows a surrogate in its program as the error rune, which a .NET string can hold where 9front prints the surrogate's bytes
    Given 9front prints the bytes of a surrogate sed cannot read as a rune, so this runs on Fog alone
    When rc runs the script
      """
      echo XY | tr XY '\xd800\xdfff' >/tmp/p
      sed -f /tmp/p /dev/null >[2=1] | xd -c
      """
    Then it prints
      """
      0000000   s  e  d  :     U  n  r  e  c  o  g  n  i  z  e
      0000010   d     c  o  m  m  a  n  d  :    ef bf bd ef bf
      0000020  bd \n
      0000022 
      """

  @FOG_RC_RUN_317
  Scenario: awk's options, its syntax and fatal errors, warnings and escapes, as 9front's awk has them
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      echo 'a	b:c' >d
      awk
      ~ $status 'awk '[0-9]*': usage' && echo usage status
      awk -- 'BEGIN { print "dashes" }'
      awk -safe 'BEGIN { print "safe" }'
      awk -sx 'BEGIN { print "s" }'
      awk -f
      ~ $status 'awk '[0-9]*': FATAL' && echo FATAL status
      awk -Ft '{ print $2 }' d
      awk -F t '{ print $2 }' d
      awk -F: '{ print $2 }' d
      awk -F '' '{ print $1 }' d
      awk -F
      awk -v 'x=1' 'BEGIN { print x }'
      awk -v 'BEGIN { print "v" }'
      awk -v -x 'BEGIN { print "vx" }'
      awk -x 'BEGIN { print "x" }'
      awk -d
      echo d status $status
      awk -s
      echo 'BEGIN { print "one" }' >p1; echo 'BEGIN { print "two" }' >p2
      awk -f p1 -f p2
      awk 'BEGIN { print 1'
      ~ $status 'awk '[0-9]*': syntax error' && echo syntax status
      awk 'BEGIN { print ((1) }'
      awk 'BEGIN { x = [1] }'
      awk 'BEGIN { print 1 }}}'
      awk 'BEGIN { print 1 ))'
      awk 'BEGIN { print a[1]]] }'
      awk 'BEGIN { x = ; y = ; z = ; w = ; }'
      awk 'function f(a) { return a +* 1 }
      BEGIN { f(1) }'
      echo 'BEGIN {
      	x = 1
      	y = +* 2
      }' >p3; awk -f p3
      echo a | awk '{ print 1/0 }'
      ~ $status 'awk '[0-9]*': FATAL' && echo FATAL status
      awk '{ print 1/0 }' d
      awk 'BEGIN { print log(-1), exp(1000) }'
      awk 'BEGIN { exit 3 }'
      ~ $status 'awk '[0-9]*': error' && echo error status
      awk 'BEGIN { print "\x41\x4a\x4F\x6f\x7e" }'
      awk 'BEGIN { print "\x4g" }'
      awk 'BEGIN { print "a\
      b" }'
      awk 'BEGIN { printf "%d %d %d\n", 2147483648, -2147483649, 1e30 }'
      awk 'BEGIN { printf "%c%c\n", 65, 256 }' | xd -c
      awk 'BEGIN { x = 2^31; print int(x), int(-x), int(1e300) }'
      awk 'BEGIN { print substr("hello", 2147483648), substr("hello", -1e300, 3) }'
      """
    Then it prints
      """
      usage: awk [-F fieldsep] [-d] [-mf n] [-mr n] [-safe] [-v var=value] [-f programfile | 'program'] [file ...]
      usage status
      dashes
      safe
      s
      awk: no program filename

      FATAL status
      b:c
      b:c
      c
      a
      awk: field separator FS is empty

      awk: field separator FS is empty

      awk: no program given

      1
      awk: no program given

      vx
      x
      awk: unknown option -x ignored

      d status 
      awk: no program given

      one
      two
      awk: syntax error at line 1
       context is
      	 >>>  <<< 
      awk: illegal statement at line 1
      	missing }
      syntax status
      awk: syntax error at line 1
       context is
      	BEGIN { print ((1) >>>  } <<< 
      awk: illegal statement at line 1
      	missing )
      awk: syntax error at line 1
       context is
      	BEGIN { x = >>>  [ <<< 
      awk: illegal statement at line 1
      awk: extra } at line 1
       context is
      	BEGIN { print 1 >>>  }} <<< 
      awk: syntax error at line 1
      	2 extra }'s
      awk: bailing out at line 1
      awk: extra ) at line 1
       context is
      	BEGIN { print 1 >>>  ) <<< 
      awk: syntax error at line 1
      awk: illegal statement at line 1
      	missing }
      	2 extra )'s
      awk: extra ] at line 1
       context is
      	BEGIN { print >>>  a[1]] <<< 
      awk: syntax error at line 1
      awk: illegal statement at line 1
      	2 extra ]'s
      awk: syntax error at line 1
       context is
      	BEGIN { x = >>>  ; <<< 
      awk: illegal statement at line 1
      awk: syntax error at line 1
      awk: syntax error at line 1 in function f
       context is
      	function f(a) { return a >>>  +* <<<  1 }
      awk: illegal statement at line 2 in function f
      awk: syntax error at p3:3
       context is
      		y = >>>  +* <<<  2
      awk: illegal statement at p3:4
      awk: division by zero
       input record :1
       source line 1
      FATAL status
      awk: division by zero
       input record d:1
       source line 1
      1 1
      awk: log argument out of domain
       source line 1
      awk: exp result out of range
       source line 1
      error status
      AJOo~
      g
      a
      b
      -2147483648 -2147483648 -2147483648
      0000000   A c4 80 \n
      0000004 
      2147483648 -2147483648 1e+300
      hello hel
      """

  @FOG_RC_RUN_318
  Scenario: awk's variables, numbers from strings, ARGV and assignments, escapes, fields, separators and records
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      echo 'a b c' >r
      echo '  lead  and  trail  ' >sp
      awk 'BEGIN { print NF, NR, FNR, RSTART, RLENGTH, length(NF), length(FILENAME) "|" FILENAME "|" }'
      awk 'BEGIN { n = 0; for (k in SYMTAB) n++; print (n > 10), ("NF" in SYMTAB) }'
      awk 'BEGIN { print ARGC; for (i = 0; i < ARGC; i++) print i, ARGV[i], ARGV[i] + 0, (ARGV[i] < 10) }' 1 2.5 x 0x10 1e3 ' 7 ' 007
      awk 'BEGIN { print (ENVIRON["user"] != ""), (length(ENVIRON) > 0) }'
      awk -safe 'BEGIN { print length(ENVIRON) }'
      awk 'BEGIN { x = "1e3"; y = " 12 "; z = ".5"; w = "0x1A"; t = "+3"; print x + 0, y + 0, z + 0, w + 0, t + 0 }'
      echo '1e3 12 .5 0x1A 0 00 -0 1. +7 1e 3x .e1 0.0e0' | awk '{ for (i = 1; i <= NF; i++) print $i, ($i == $i + 0), ($i < 2), ($i "" < 2) }'
      awk 'BEGIN { print "a\tb\nc\\d\/e\"f\bg\fh\ri\101\1012\7\q\z" }' | xd -c
      awk 'BEGIN { print "\1\12\123\1234" }' | xd -c
      awk -v 's=a\tb\nc\\' 'BEGIN { print s }'
      awk 'BEGIN { s = "x
      y"; print s }'
      awk '{ print x, $0 }' 'x=1' r 'x=2' r
      awk '{ print FILENAME, FNR, NR }' r - r <r
      awk 'END { print NR, FILENAME }' /dev/null r
      awk '{ NF = 5; print; print NF; NF = 2; print; $7 = "x"; print; print NF }' r
      awk '{ $3 = ""; print; print NF }' r
      awk 'BEGIN { OFS = "-" } { $1 = $1; print; print $0 }' sp
      awk 'BEGIN { OFS = "-" } { print; $2 = "Q"; print }' sp
      awk '{ print NF; for (i = 1; i <= NF; i++) printf "[%s]", $i; print "" }' sp
      awk -F, '{ print NF, $2 }' r
      echo 'a,b,,c' | awk -F, '{ print NF, $3, $4 }'
      echo 'a	b		c' | awk -F'\t' '{ print NF, $3, $4 }'
      echo 'aXXbXc' | awk -F'X+' '{ print NF, $2, $3 }'
      echo 'abc' | awk 'BEGIN { FS = "" } { print NF, $1, $3 }'
      echo 'héllo' | awk 'BEGIN { FS = "" } { print NF, $2 }'
      {echo 'a b'; echo 'c d'; echo; echo; echo 'e f'; echo g} >para
      awk 'BEGIN { RS = "" } { print NR ": " $0 "|" NF }' para
      awk 'BEGIN { RS = ""; FS = "x" } { print NF }' para
      awk 'BEGIN { RS = "c" } { print NR "[" $0 "]" }' para
      awk 'BEGIN { FS = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" } { print $1 }' r
      awk 'BEGIN { x[1] = 1; x = 2 }'
      awk 'function f() { } BEGIN { f = 2 }'
      awk 'BEGIN { x[1] = 1; print x }'
      awk 'BEGIN { x = 1; x[1] = 2 }'
      awk '{ $0 = "p q r s"; print NF, $4; NF = 2; print $0 }' r
      awk '{ print $(NF+2) "|" NF }' r
      awk '{ $(NF+2) = "z"; print; print NF }' r
      awk 'BEGIN { getline; print "got", $0, NR }' <r
      awk 'BEGIN { while ((getline line < "r") > 0) print "l", line; print (getline x < "/nonesuch") }'
      awk 'BEGIN { "echo hi" | getline v; print v; close("echo hi"); "echo hi" | getline; print $0, NF }'
      awk '{ getline; print "after", $0 }' para
      awk 'NR == 1 { getline x; print "x", x, NR, $0 }' para
      awk 'BEGIN { printf "%s %d %5.2f %x %o %c %e %g %%\n", "s", 42.9, 3.14159, 255, 8, "hello", 1234.5, 0.0001 }'
      awk 'BEGIN { printf "%-5s|%5s|%.2s|%*d|\n", "ab", "cd", "efgh", 4, 7 }'
      awk 'BEGIN { x = sprintf("%d%%", 50); print x, length(x) }'
      awk 'BEGIN { CONVFMT = "%.2g"; x = 3.14159; y = x ""; print y; OFMT = "%.3f"; print x, 17 }'
      awk 'BEGIN { print log(0) }'
      awk 'BEGIN { print length() }' <r
      awk '{ print length(), length }' r
      awk 'BEGIN { print index("hello", "ll"), index("hello", ""), index("", "a"), substr("hello", 0), substr("hello", 2, 2), substr("hello", 4, 100), substr("hello", -1, 3) }'
      awk 'BEGIN { print toupper("aBc1é"), tolower("AbC1É") }'
      awk 'BEGIN { n = split("a:b:c", a, ":"); print n, a[1], a[3]; n = split("  x  y ", b); print n, b[1], b[2]; n = split("abc", c, ""); print n, c[2]; n = split("", d); print n }'
      awk 'BEGIN { s = "aaa"; n = gsub(/a/, "b&b", s); print n, s; t = "hello"; sub(/l+/, "[&]", t); print t; u = "xyz"; gsub(/x*/, "-", u); print u }'
      awk 'BEGIN { print match("foobar", /o+/), RSTART, RLENGTH; print match("x", /y/), RSTART, RLENGTH }'
      awk 'BEGIN { srand(1); a = rand(); srand(1); b = rand(); print (a == b), (a < 1) }'
      awk 'BEGIN { print int(3.9), int(-3.9), sqrt(16), exp(0), log(1), sin(0), cos(0), atan2(0, 1) }'
      awk 'BEGIN { x["a"] = 1; x["b"] = 2; delete x["a"]; for (k in x) print k; delete x; print length(x) }'
      awk 'BEGIN { a[1,2] = 3; for (k in a) { split(k, p, SUBSEP); print p[1], p[2] }; print ((1,2) in a) }'
      awk 'BEGIN { system("echo sys"); print "after" }'
      awk 'BEGIN { print "to cat" | "cat"; close("cat"); print "out" > "/tmp/ak/o"; close("/tmp/ak/o"); print "app" >> "/tmp/ak/o"; close("/tmp/ak/o"); while ((getline l < "/tmp/ak/o") > 0) print l }'
      awk 'BEGIN { printf "e" > "/dev/stderr" }'; echo
      awk 'BEGIN { print -0, 0 * -1, 1 / 3, 100000000, 1e6, 123456789012 }'
      awk 'BEGIN { x = 010; y = "010" + 0; print x, y }'
      awk 'BEGIN { print (1 == 1.0), ("1" == 1), ("a" < "b"), ("10" < "9"), (10 < 9) }'
      awk 'BEGIN { print length(12345), length(1/3) }'
      awk 'BEGIN { $0 = "a b c"; print NF; $5 = "e"; print; print NF }'
      awk 'BEGIN { $3 = "c"; print; print NF }'
      """
    Then it prints
      """
      0 0 0 0 0 1 0||
      1 1
      8
      0 awk 0 0
      1 1 1 1
      2 2.5 2.5 1
      3 x 0 0
      4 0x10 16 0
      5 1e3 1000 0
      6  7  7 1
      7 007 7 1
      0 1
      0
      1000 12 0.5 26 3
      1e3 1 0 1
      12 1 0 1
      .5 1 1 1
      0x1A 1 0 1
      0 1 1 1
      00 1 1 1
      -0 1 1 1
      1. 1 1 1
      +7 1 0 1
      1e 0 1 1
      3x 0 0 0
      .e1 0 1 1
      0.0e0 1 1 1
      0000000   a \t  b \n  c  \  d  /  e  "  f \b  g 0c  h \r
      0000010   i  A  A  2 07  q  z \n
      0000018 
      0000000  01 \n  S  S  4 \n
      0000006 
      a	b
      c\
      awk: non-terminated string x... at line 2
       context is
      	BEGIN { s = "x >>> 
       <<< 
      awk: syntax error at line 3
      awk: illegal statement at line 3
      	missing }
      1 a b c
      2 a b c
      r 1 1
      - 1 2
      r 1 3
      1 r
      a b c
      5
      a b c
      a b c    x
      7
      a b 
      3
      lead-and-trail
      lead-and-trail
        lead  and  trail  
      lead-Q-trail
      3
      [lead][and][trail]
      1 
      4  c
      4  c
      3 b c
      3 a c
      5 é
      1: a b
      c d|4
      2: e f
      g|3
      2
      2
      1[a b
      ]
      2[ d


      e f
      g
      ]
      awk: field separator aaaaaaaaaa... is too long
       source line 1
      awk: can't assign to x; it's an array name.
       source line 1
      awk: can't assign to f; it's a function.
       source line 1
      awk: can't read value of x; it's an array name.
       source line 1
      awk: can't assign to x; it's an array name.
       source line 1
      4 s
      p q r s
      |3
      a b c  z
      5
      got a b c 1
      l a b c
      -1
      hi
      hi 1
      after c d
      after 
      after g
      x c d 2 a b
      s 42  3.14 ff 10 h 1.234500e+03 0.0001 %
      ab   |   cd|ef|   7|
      50% 3
      3.1
      3.1 17
      1
      awk: log argument out of domain
       source line 1
      0
      5 5
      3 1 0 hello el lo hel
      ABC1É abc1é
      3 a c
      2 x y
      3 b
      0
      3 babbabbab
      he[ll]o
      -y-z-
      2 2 2
      0 0 -1
      1 1
      3 -3 4 1 0 0 1 0
      b
      0
      1 2
      1
      sys
      after
      to cat
      out
      app
      e
      0 -0 0.333333 100000000 1000000 123456789012
      8 8
      1 1 1 1 0
      5 8
      3
      a b c  e
      5
        c
      3
      """

  @FOG_RC_RUN_319
  Scenario: awk's functions, printf, arithmetic, substr, split, sub and gsub, its regular expressions, getline, redirections, close and system
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      echo 'a b c' >r
      awk 'function f(a, b) { return a + b } BEGIN { print f(1, 2), f(1), f(), f(1, 2, 3) }'
      awk 'function g(a) { a[1] = 5 } BEGIN { g(x); print x[1] }'
      awk 'function h(a) { return a } BEGIN { print h(h) }'
      awk 'function k(n) { return n <= 1 ? 1 : n * k(n - 1) } BEGIN { print k(10) }'
      awk 'function m(a) { a = 7; return } BEGIN { b = 3; m(b); print b, m(b) "|" }'
      awk 'function n() { next } { n(); print "no" } END { print "end" }' r
      awk 'function e() { exit 4 } BEGIN { e(); print "no" }'
      ~ $status 'awk '[0-9]*': error' && echo error status
      awk 'function z(a) { return a[1] } BEGIN { q[1] = 9; print z(q) }'
      awk 'function y(a) { split("p q", a) } BEGIN { y(w); print w[2] }'
      awk 'function u(a, b, c, d, e, f, g, h, i, j, k, l, m, n, o, p, q, r, s, t, u1, v, w, x, y, z, a1, b1, c1, d1, e1, f1, g1, h1, i1, j1, k1, l1, m1, n1, o1, p1, q1, r1, s1, t1, u2) { return 1 } BEGIN { print u() }'
      awk 'BEGIN { break }'
      awk 'BEGIN { continue }'
      awk 'BEGIN { next }'
      awk 'BEGIN { getline x < "r"; while (1) { if (++i > 3) break; continue }; print i }'
      awk 'BEGIN { printf "%ld %hd %u %i %5.1f %X %E %G\n", 2147483649, 70000, -1, 3.7, 2.25, 255, 1e10, 1e-10 }'
      awk 'BEGIN { printf "%c%c%c|\n", 256, "", 65.9 }' | xd -c
      awk 'BEGIN { printf "%d %s\n", "12abc", 12 }'
      awk 'BEGIN { printf "%5%|%-3c|%3c|\n", "x", "y" }'
      awk 'BEGIN { printf "%z\n" }'
      awk 'BEGIN { printf "%d %d\n", 1 }'
      awk 'BEGIN { printf "%s" }'; echo
      awk 'BEGIN { x = 5 % 0 }'
      awk 'BEGIN { x = 5; x /= 0 }'
      awk 'BEGIN { x = 5; x %= 0 }'
      awk 'BEGIN { print 2^10, 2^-1, 2^0.5, (-8)^(1/3), 0^0, 3^31, 2**3 }'
      awk 'BEGIN { x = 2; x ^= 3; print x; y = 2; y ^= 0.5; print y; z = 7; z %= 3; print z; w = 7.5; w %= 2; print w; v = -7; v %= 3; print v }'
      awk 'BEGIN { print -7 % 3, 7 % -3, 7.5 % 2 }'
      awk 'BEGIN { x = "abc"; print substr(x, 2), substr(x, 1, 0), substr(x, 1, -1), substr(x, 0, 2), substr(x, 3, 5), substr(x, 4), substr(x, 1.5, 1.5), substr("", 1) "|" }'
      awk 'BEGIN { print substr("héllo", 2, 2), length("héllo"), index("héllo", "l"), index("abc", "c"), index("", ""), index("a", "") }'
      awk 'BEGIN { n = split("a1b22c", a, /[0-9]+/); print n, a[1], a[2], a[3]; n = split("a b", b, " "); print n; n = split(" a  b ", c, / /); print n, c[1] "|" c[2]; n = split("abc", d, "b"); print n, d[1], d[2] }'
      awk 'BEGIN { n = split("aXbXc", a, "X"); print n; n = split("a..b", b, "."); print n, b[2] "|"; n = split("aaa", c, "aa"); print n, c[1] "|" c[2] "|" }'
      awk 'BEGIN { s = "a&b"; gsub(/&/, "\\&", s); print s; t = "x"; sub(/x/, "[\\\\&]", t); print t; u = "y"; sub(/y/, "\\\\\\&", u); print u; v = "z"; sub(/z/, "a\\b", v); print v }'
      awk 'BEGIN { s = "hello"; gsub(/l/, "L", s); print s; n = gsub(/z/, "y", s); print n; $0 = "a b a"; gsub(/a/, "x"); print; print $1 }'
      awk 'BEGIN { s = "aaa"; print gsub(/^a/, "b", s), s; t = "abc"; print gsub(/$/, "!", t), t; u = "abc"; print gsub(//, "-", u) }'
      awk 'BEGIN { print match("abc", "b"), match("abc", /^b/), match("aXb", "[A-Z]"), RSTART, RLENGTH }'
      awk 'BEGIN { print ("abc" ~ /[[:alpha:]]+/), ("x-y" ~ /[^-]/), ("a]" ~ /[]a]/), ("^" ~ /[\^]/), ("a" ~ /[^[]/) }'
      awk 'BEGIN { print ("a.b" ~ "a\\.b"), ("axb" ~ "a\\.b"), ("a\\b" ~ /a\\b/), ("é" ~ /\xc3/), ("é" ~ /^.$/) }'
      awk 'BEGIN { print ("A" ~ /\101/), ("A" ~ /\x41/), ("\t" ~ /\t/), ("/" ~ /\//), ("ab" ~ /a\b/) }'
      awk 'BEGIN { r = "^[0-9]+$"; print ("123" ~ r), ("12a" ~ r); r = "("; print ("(" ~ r) }'
      awk 'BEGIN { while (("echo a b; echo c" | getline line) > 0) print "[" line "]"; close("echo a b; echo c") }'
      awk 'BEGIN { print (getline line < "/nonesuch"), ("cat /nonesuch >[2]/dev/null" | getline z) }'
      awk 'BEGIN { print "x" > "/nonesuch/f" }'
      awk 'BEGIN { print "a" > "/tmp/ak/w1"; print "b" > "/tmp/ak/w1"; close("/tmp/ak/w1"); print "c" >> "/tmp/ak/w1"; close("/tmp/ak/w1"); system("cat /tmp/ak/w1") }'
      awk 'BEGIN { print close("never") }'
      awk 'BEGIN { x = close("never"); y = close("/tmp/ak/w1"); print x, y }'
      awk 'BEGIN { print "p" | "cat"; x = close("cat"); print x }'
      awk 'BEGIN { "exit 3" | getline; x = close("exit 3"); print x }'
      awk 'BEGIN { print "q" | "exit 2"; x = close("exit 2"); print x }'
      awk 'BEGIN { print system("exit 5"), system("echo t"), system("") }'
      awk 'BEGIN { fflush(); fflush("/dev/stdout"); print "f"; fflush("nonesuch") }'
      awk 'BEGIN { for (i = 0; i < 40; i++) print i > ("/tmp/ak/many" i) }'
      awk 'BEGIN { getline line < "-"; print "dash", line }' <r
      awk 'BEGIN { printf "%s\n", "a" > "/dev/stdout"; print "b" > "/dev/stderr"; print "c" > "-" }'
      awk 'BEGIN { x = 1; x++; ++x; x--; --x; print x, x++ + ++x, -x, +x, !x, !0 }'
      awk 'BEGIN { print 1 < 2 ? "y" : "n" }'
      awk 'BEGIN { print (1 < 2 ? "y" : "n"); print (1 && 0), (1 || 0), (0 || ""), ("a" && 1), !"" }'
      awk 'BEGIN { a = "3x"; b = a + 0; c = a * 1; print b, c, a "" }'
      awk 'BEGIN { print 017 + 0, 1e3, .5, 5., 0x10 + 0, "0x10" + 0 }'
      awk 'BEGIN { x[1]; print length(x), (1 in x), (2 in x) }'
      awk 'BEGIN { s = sprintf("%c", 228); print length(s) }'
      awk 'BEGIN { printf "%.3s|%.0d|%+d|% d|%05d|%x|\n", "héllo", 0, 5, 5, 42, -1 }'
      awk '{ print NR ": " $0 }' r r
      awk '/a/,/c/ { print "range", $0 } END { print NR }' r
      awk 'BEGIN { while (("echo 1; echo 2" | getline) > 0) n++; print n, NR, $0 }'
      awk '{ $2 = ""; print NF, $0 }' r
      awk 'BEGIN { $0 = "x y"; $3 = "z"; print NF, $0; $1 = ""; print $0 }'
      """
    Then it prints
      """
      3 1 0 3
      awk: function f called with 3 args, uses only 2
       source line 1
      5
      awk: can't use function h as argument in h
       source line 1
      3628800
      3 |
      awk: next is illegal inside a function at line 1 in function n
       context is
      	function n() { next >>>  } <<< 
      error status
      9
      q
      1
      awk: break illegal outside of loops at line 1
       context is
      	BEGIN { break >>>  } <<< 
      awk: continue illegal outside of loops at line 1
       context is
      	BEGIN { continue >>>  } <<< 
      awk: illegal break, continue, next or nextfile from BEGIN
       source line 1
      4
      -2147483648 70000 4294967295 3   2.3 FF 1.000000E+10 1E-10
      0000000  c4 80  A  | \n
      0000005 
      12 12
      x|y|
      awk: weird printf conversion %z
       source line 1
      awk: not enough args in printf(%z
      )
       source line 1
      awk: not enough args in printf(%d %d
      )
       source line 1
      awk: not enough args in printf(%s)
       source line 1

      awk: division by zero in mod
       source line 1
      awk: division by zero in /=
       source line 1
      awk: division by zero in %=
       source line 1
      1024 0.5 1.41421 1 1 617673396283947 8
      awk: pow argument out of domain
       source line 1
      8
      1.41421
      1
      1.5
      -1
      -1 1 1.5
      bc   ab c  a |
      él 5 3 3 0 1
      3 a b c
      2
      5 |a
      2 a c
      3
      3 |
      2 |a|
      a&b
      [\x]
      \&
      a\b
      heLLo
      0
      x b x
      x
      1 baa
      1 abc!
      4
      2 0 2 2 1
      0 1 1 1 1
      1 0 1 0 1
      1 1 1 1 0
      1 0
      awk: regexp (: parsing error
       source line 1
      [a b]
      [c]
      -1 0
      awk: can't open file /nonesuch/f
       source line 1
      a
      b
      c
      awk: syntax error at line 1
       context is
      	BEGIN { print >>>  close <<< ("never") }
      awk: illegal statement at line 1
      awk: syntax error at line 1
       context is
      	BEGIN { x = >>>  close <<< ("never"); y = close("/tmp/ak/w1"); print x, y }
      awk: illegal statement at line 1
      awk: syntax error at line 1
       context is
      	BEGIN { print "p" | "cat"; x = >>>  close <<< ("cat"); print x }
      awk: illegal statement at line 1
      awk: syntax error at line 1
       context is
      	BEGIN { "exit 3" | getline; x = >>>  close <<< ("exit 3"); print x }
      awk: illegal statement at line 1
      awk: syntax error at line 1
       context is
      	BEGIN { print "q" | "exit 2"; x = >>>  close <<< ("exit 2"); print x }
      awk: illegal statement at line 1
      1 t
      0 0
      f
      awk: /tmp/ak/many37 makes too many open files
       source line 1
      dash a b c
      b
      a
      1 4 -3 3 0 1
      awk: syntax error at line 1
       context is
      	BEGIN { print 1 >>>  < <<<  2 ? "y" : "n" }
      awk: illegal statement at line 1
      y
      0 1 0 1 1
      3 3 3x
      15 1000 0.5 5 00 16
      1 1 0
      1
      hél|0|+5| 5|00042|ffffffff|
      1: a b c
      2: a b c
      range a b c
      1
      2 0 2
      3 a  c
      3 x y z
       y z
      """

  @FOG_RC_RUN_320
  Scenario: awk's grammar: -safe, misplaced functions and statements, escapes, operators, control flow and builtins
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      echo 'a b c' >r
      awk -safe 'BEGIN { system("echo no") }'
      awk -safe 'BEGIN { "echo no" | getline }'
      awk -safe 'BEGIN { getline x < "r" }'
      awk -safe 'BEGIN { print "x" > "f" }'
      awk -safe 'BEGIN { print "x" >> "f" }'
      awk -safe 'BEGIN { print "x" | "cat" }'
      awk -safe '{ print }' r
      awk 'function f() { function g() { } }'
      awk 'BEGIN { return 1 }'
      awk 'function f() { nextfile } BEGIN { }'
      awk 'BEGIN { print index("abc", /b/) }'
      awk 'BEGIN { x[1] = 1 } function x() { }'
      awk 'function f() { } function f() { }'
      awk 'function f(f) { }'
      awk 'function f(a, a) { }'
      awk 'BEGIN { x[1] = 1; x() }'
      awk 'function g() { } BEGIN { g[1] = 1 }'
      awk 'function h(a) { a[1] = 1; a = 2 }'
      awk 'BEGIN { print "a\fb\rc\bd\ve\af" }' | xd -c
      awk 'BEGIN { print "\08\777\x" }' | xd -c
      awk 'BEGIN { print "\x6a6b6c6d6e6f70" }' | xd -c
      awk 'BEGIN { print "abc
      " }'
      awk 'BEGIN { x = 1; x += 2; x -= 1; x *= 3; x /= 2; x %= 4; x ^= 2; print x; print 1 >= 2, 1 <= 2, 1 != 2, (1 > 0) }'
      awk 'BEGIN { print 2 > "/dev/stdout"; print 3 >> "/dev/stdout"; print 4 | "cat"; close("cat"); print !1, -1, 1 - -1, 1 + +1 }'
      awk 'BEGIN { if (1) print "if"; else print "else"; if (0) print "no"; else print "else2"; i = 0; do { i++ } while (i < 3); print i; while (i-- > 0) ; print i; for (;;) break; for (k = 0; k < 2; k++) continue; print k }'
      awk 'BEGIN { a["x"]; for (k in a) delete a[k]; print length(a); print (("x") in a) }'
      awk 'BEGIN{print 1,2}END{print 3}' </dev/null
      awk 'BEGIN { print 1 } # comment
      END { print 2 }' </dev/null
      awk '
      BEGIN {
      	x = 1 \
      	+ 2
      	print x
      }'
      awk 'BEGIN { printf("%d-%d\n", 1, 2); print(1, 2); print (1)(2) }'
      awk 'BEGIN { getline < "r"; print $1; getline v < "r"; print v; "echo q" | getline; print; "echo w" | getline u; print u }'
      awk 'BEGIN { $0 = "1 2"; print $1 + $2, $NF, $(1), -$1, !$1 }'
      awk 'BEGIN { print length "x"; print length("ab") 1 }'
      awk 'BEGIN { x = y = 3; print x, y; print 1 " " 2, 1 2 }'
      awk 'BEGIN { n = split("a b", arr); print arr[1] arr[2]; print substr("abc", 2) substr("abc", 1, 1) }'
      awk 'BEGIN { print 10 % 3 * 2, 2 ^ 3 ^ 2, -2 ^ 2, 1 - 1 - 1, 8 / 2 / 2 }'
      awk 'BEGIN { print 1; ;; print 2 }'
      awk '/a/' r; awk '!/x/' r; awk 'NR == 1, NR == 2' r; awk '$1 == "a" { print "A" } $2 ~ "b" { print "B" } $3 !~ "z" { print "C" }' r
      awk 'BEGIN { print utf("é"), utf("a") }'
      awk 'BEGIN { x = "A"; printf "%c|%c\n", x, "BC" }'
      awk 'BEGIN { print 1,
      2 }'
      awk 'BEGIN { print (1,2) in a }'
      awk 'BEGIN { a[1,2]; print ((1,2) in a) }'
      awk 'BEGIN { x = (1 > 2) ? "a" : "b"; print x; print 1 ? 2 ? "c" : "d" : "e" }'
      awk 'BEGIN { print -"3", +"4x", !"a" }'
      awk 'BEGIN { $3 = "x"; $0 = $0; print NF }'
      awk 'BEGIN { print toupper(substr("hello", 1, 1)) substr("hello", 2) }'
      awk '{ print > "/tmp/ak/out" } END { close("/tmp/ak/out"); while ((getline l < "/tmp/ak/out") > 0) print "o", l }' r
      awk 'BEGIN { printf "%s %s %s\n", "a", "b" > "/dev/stderr" }'
      awk 'BEGIN { print > "/dev/stdout" }' </dev/null
      awk 'func f() { return 3 } BEGIN { print f() }'
      awk 'BEGIN { print sin(1) > 0.8, cos(1) < 0.6, atan2(1, 1), exp(1), log(10), sqrt(2), int("3.9x") }'
      awk 'BEGIN { srand(); srand(5); print srand(7), srand() }'
      awk 'BEGIN { print length(a), length(), length("") }' </dev/null
      awk 'BEGIN { getline line; print line, NR }' </dev/null
      awk 'BEGIN { while ((getline l) > 0) print "l", l }' <r
      awk 'END { print $0, NF }' r
      awk '{ $0 = "x y" } END { print $0, NF }' r
      awk '{ $2 = "q" } END { print $0 "|" NF }' r
      awk '{ getline < "r" } END { print $0, NF }' r
      echo 3 | awk 'END { print $0 + 0, "[" $0 "]" }'
      awk 'BEGIN { getline; print $0; getline; print "[" $0 "]", NF }' <r
      """
    Then it prints
      """
      no
      awk: cmd | getline is unsafe at line 1
       context is
      	BEGIN { "echo no" | getline >>>  } <<< 
      awk: print > is unsafe at line 1
       context is
      	BEGIN { print "x" > "f" >>>  } <<< 
      awk: print >> is unsafe at line 1
       context is
      	BEGIN { print "x" >> "f" >>>  } <<< 
      awk: print | is unsafe at line 1
       context is
      	BEGIN { print "x" | "cat" >>>  } <<< 
      a b c
      awk: illegal nested function at line 1 in function f
       context is
      	function f() { >>>  function <<<  g() { } }
      awk: syntax error at line 1 in function f
      awk: illegal statement at line 1 in function f
      awk: return not in function at line 1
       context is
      	BEGIN { >>>  return <<<  1 }
      awk: syntax error at line 1
      awk: illegal statement at line 1
      awk: nextfile is illegal inside a function at line 1 in function f
       context is
      	function f() { nextfile >>>  } <<< 
      awk: index() doesn't permit regular expressions at line 1
       context is
      	BEGIN { print index("abc", >>>  /b/) <<< 
      awk: x is an array, not a function at line 1
       context is
      	BEGIN { x[1] = 1 } function >>>  x <<< () { }
      awk: syntax error at line 1 in function x
      awk: bailing out at line 1 in function x
      awk: you can't define function f more than once at line 1
       context is
      	function f() { } function >>>  f <<< () { }
      awk: syntax error at line 1 in function f
      awk: bailing out at line 1 in function f
      awk: `f' is both function name and argument name at line 1
       context is
      	function f(f) { >>>  } <<< 
      awk: duplicate argument a at line 1 in function f
       context is
      	function f(a, >>>  a <<< ) { }
      awk: syntax error at line 1 in function f
      awk: bailing out at line 1 in function f
      awk: calling undefined function x
       source line 1
      awk: g is a function, not an array at line 1
       context is
      	function g() { } BEGIN { >>>  g[1] <<< 
      0000000   a 0c  b \r  c \b  d 0b  e 07  f \n
      000000c 
      0000000  \n
      0000001 
      0000000  ff \n
      0000002 
      awk: non-terminated string abc... at line 2
       context is
      	BEGIN { print "abc >>> 
       <<< 
      awk: syntax error at line 3
      awk: illegal statement at line 3
      	missing }
      awk: syntax error at line 1
       context is
      	BEGIN { x = 1; x += 2; x -= 1; x *= 3; x /= 2; x %= 4; x ^= 2; print x; print 1 >>>  >= <<< 
      awk: illegal statement at line 1
      2
      3
      4
      0 -1 2 2
      if
      else2
      3
      -1
      2
      0
      0
      1 2
      3
      1
      2
      3
      1-2
      1 2
      12
      a

      q
      w
      3 2 1 -1 0
      0x
      21
      3 3
      1 2 12
      ab
      bca
      2 512 -4 -1 2
      1
      2
      a b c
      a b c
      a b c
      A
      B
      C
       
      A|B
      1 2
      0
      1
      b
      c
      -3 4x 0
      1
      Hello
      o a b c
      awk: not enough args in printf(%s %s %s
      )
       source line 1

      3
      awk: syntax error at line 1
       context is
      	BEGIN { print sin(1) > >>>  0.8, <<< 
      awk: illegal statement at line 1
      5 7
      0 0 0
       0
      l a b c
       0
      x y 2
      |0
      a b c 3
      3 []
      a b c
      [] 0
      """

  @FOG_RC_RUN_321
  Scenario: awk says a regular expression has a newline in it, as far as it read
    Given 9front prints what its buffer held past the expression, so this runs on Fog alone
    When rc runs the script
      """
      awk 'BEGIN { print ("a" ~ /b
      /) }'
      """
    Then it prints
      """
      awk: newline in regular expression b... at line 2
       context is
      	BEGIN { print ("a" ~ /b >>> 
       <<< 
      awk: syntax error at line 2
      awk: illegal statement at line 2
      """

  @FOG_RC_RUN_322
  Scenario: awk's errors at a line before the program's last, its options at their edges, its standard files closed, letters at the ends of their ranges, the indefinite integer, infinity converted, runes cut short and its seed
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      awk 'BEGIN { print 1/0 }
      END { }'
      echo 'ab c' | awk -F '' '{ print $1 }'
      echo 'a:b' | awk -F : '{ print $2 }'
      awk -v
      awk 'BEGIN { print "a"; close("/dev/stdout"); print "b" }'
      awk 'BEGIN { close("/dev/stderr"); print 1/0 }'
      awk 'BEGIN { close("/dev/stdout"); print "a" > "/dev/stdout"; printf "b\n" > "/dev/stderr" }' >[2=1]
      awk 'BEGIN { Z = 1; print Z }'
      awk 'BEGIN { print "\x4'^A^'\x4'^F^'" }'
      awk 'BEGIN { printf "%c%c", 1e30, 2^63 }' | xd -c
      awk 'BEGIN { CONVFMT = "<%g>"; x = "1e400" + 0; print (x "") }'
      awk 'BEGIN { print length("a\303"), length("\303\251") }'
      awk 'BEGIN { print rand(), srand(2) }'
      awk - </dev/null
      awk -safe -safe 'BEGIN { print "x" > "f" }'
      cat f >[2]/dev/null
      awk 'BEGIN { printf "out "; print log(-1) }' >[2=1]
      awk 'BEGIN { printf "out "; print 1/0 }' >[2=1]
      echo a | awk '{ print 1/0 }' -
      awk 'BEGIN { x = ; y[1] = 2 }'
      awk 'BEGIN { print 1 }}'
      awk 'BEGIN { { print 1'
      """
    Then it prints
      """
      awk: division by zero
       source line 1
      ab
      awk: field separator FS is empty

      b
      awk: no program given

      a
      b
      awk: can't open file /dev/stdout
       source line 1
      1
      JO
      0000000  00 00
      0000002 
      Inf
      1 1
      0.748951 1
      awk: syntax error at line 1
       context is
      	 >>>  <<< 
      awk: bailing out at line 1
      awk: print > is unsafe at line 1
       context is
      	BEGIN { print "x" > "f" >>>  } <<< 
      out 1
      awk: log argument out of domain
       source line 1
      out awk: division by zero
       source line 1
      awk: division by zero
       input record number 1
       source line 1
      awk: syntax error at line 1
       context is
      	BEGIN { x = >>>  ; <<< 
      awk: illegal statement at line 1
      awk: extra } at line 1
       context is
      	BEGIN { print 1 >>>  }} <<< 
      awk: syntax error at line 1
      	extra }
      awk: bailing out at line 1
      awk: syntax error at line 1
       context is
      	 >>>  <<< 
      awk: illegal statement at line 1
      	2 missing }'s
      """

  @FOG_RC_RUN_323
  Scenario: awk's assignments' escapes, ENVIRON, SYMTAB's cells, numbers with blanks after them, ARGV's files, fields past their table, tables rehashed and deleted from, and fields and records rebuilt when read
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      awk -v 'x=\b\f\r\n\t\\\\\q\101\1012\12\7\9\777' 'BEGIN { printf "%s", x }' | xd -c
      awk -v 'x=a\' 'BEGIN { print x }'
      awk -v 'x=a
      b' 'BEGIN { print x }'
      e=5 l=(a b) awk 'BEGIN { print ENVIRON["e"], ENVIRON["l"] "|" }'
      e=5 awk -safe 'BEGIN { print ENVIRON["e"] "|" }'
      awk 'BEGIN { for (i = 0; i < 94; i++) e = e "e"; print 1 > ("/env/" e); print 2 > ("/env/" e "f") }'
      awk 'BEGIN { for (k in ENVIRON) if (length(k) > 90) print length(k) }'
      awk 'BEGIN { print ("OFMT" in SYMTAB), SYMTAB["OFMT"], ("$zero&null" in SYMTAB), ("0" in SYMTAB) }'
      awk 'BEGIN { print SYMTAB["NF"], SYMTAB["NR"], SYMTAB["FNR"], SYMTAB["RSTART"], SYMTAB["RLENGTH"], SYMTAB["ARGC"] }'
      awk 'BEGIN { print "0" "|" "" "|", ("" == 0), ("0" == 0) }'
      awk 'BEGIN { x = "10"; y = x + 0; print (x < 9); z = "10" + 0; print ("10" < 9) }'
      awk 'BEGIN { x[1]; SYMTAB["x"] = "s" }'
      awk 'BEGIN { x[1]; SYMTAB["x"] = 1 }'
      awk 'BEGIN { x[1]; print SYMTAB["x"] + 0 }'
      awk 'BEGIN { x[1]; print SYMTAB["x"] }'
      awk 'function f() { } BEGIN { print SYMTAB["f"] }'
      awk 'function f() { } BEGIN { SYMTAB["f"] = 1 }'
      echo 1e-400 | awk '{ print ($1 == 0) }'
      awk 'BEGIN { n = split("1 ,1\t,1\n,1\f,1\r,1\v,1 x", a, ","); for (i = 1; i <= n; i++) printf "%d", (a[i] == 1); print "" }'
      awk 'END { print NR }' '9=x'
      awk 'END { print NR }' 'x==1'
      awk 'END { print x "|", _y }' 'x=' '_y=2' </dev/null
      awk 'END { print (x < 9), (y < 9) }' 'x=10' 'y=abc' </dev/null
      awk 'BEGIN { delete ARGV[1] } { print } END { print "end" }' nonesuch
      awk '{ print } END { print x, FILENAME "|" }' 'x=1' </dev/null
      awk 'BEGIN { FILENAME = "q" } END { print FILENAME "|" }' ''
      awk 'BEGIN { ARGV[2] = "nonesuch" } END { print NR }' /dev/null
      echo a | awk -F `{awk 'BEGIN { for (i = 0; i < 100; i++) printf "x" }'} '{ print }'
      echo 'a b' | awk '{ print $1 ($0 = "q r"); print $1 }'
      echo '1 2' | awk '{ print ($1 == ($0 = 5)) }'
      echo 'a b' | awk '{ print $0 ($1 = "z") }'
      echo 1 | awk '{ print ($0 == ($1 = 7)) }'
      echo 'a b' | awk '{ $1 = "z"; y = "s"; print $0; print $1 }'
      echo 'a b' | awk '{ $1 = "z"; y = 1; print $0; print $1 }'
      echo 'a b' | awk '{ $0 = 5; print $1 }'
      echo '1 2' | awk '{ print ($2 < 10) }'
      echo 'a b c' | awk '{ NF = 1; $3 = "x"; print; print $2 "|" }'
      awk 'BEGIN { for (i = 1; i <= 450; i++) s = s " " i; $0 = s; print NF, $201, $450 }'
      awk 'BEGIN { $201 = "x"; print NF; $0 = ""; $500 = "y"; print NF }'
      awk 'BEGIN { for (i = 1; i <= 450; i++) s = s "ab" i; FS = "ab"; $0 = s; print NF, $451 }'
      echo 'aab1ab2' | awk -F 'ab' '{ print NF, $2 }'
      echo | awk -F 'ab' '{ print NF }'
      awk 'BEGIN { for (i = 1; i <= 100; i++) a[i]; for (k in a) printf "%s ", k; print ""; b[0]; for (i = 1; i <= 100; i++) b[i]; for (k in b) printf "%s ", k; print "" }'
      awk 'BEGIN { for (i = 1; i <= 100; i++) a[i]; for (i = 1; i <= 100; i += 2) delete a[i]; n = 0; for (k in a) n++; print n, length(a) }'
      awk 'BEGIN { printf "out "; x = log(-1); close("/dev/stderr"); print "end" }' >[2=1]
      awk 'BEGIN { close("/dev/stdout"); printf "b"; print 1/0 }' >[2=1]
      awk 'BEGIN { close("/dev/stderr"); print "x" > "/dev/stderr" }'
      awk 'BEGIN { close("/dev/stdout"); printf "a" > "/fd/2"; printf "e\n" > "/dev/stderr" }' >[2=1]
      awk 'BEGIN { print 1 }} x[1] = 2'
      awk 'BEGIN { print 1 }}
      x[1] = 2'
      """
    Then it prints
      """
      0000000  \b 0c \r \n \t  \  \  q  A  A  2 \n 07 \t
      000000e 
      a\
      awk: newline in string a
      b... at line 1
      5 a b|
      |
      94
      1 %.6g 1 1
      0 0 0 0 0 1
      0|| 0 1
      0
      1
      awk: can't assign to x; it's an array name.
       source line 1
      awk: can't assign to x; it's an array name.
       source line 1
      awk: can't read value of x; it's an array name.
       source line 1
      awk: can't read value of x; it's an array name.
       source line 1
      awk: can't read value of f; it's a function.
       source line 1
      awk: can't assign to f; it's a function.
       source line 1
      1
      11101110
      awk: can't open file 9=x
       source line 1
      awk: can't open file x==1
       source line 1
      | 2
      0 0
      end
      1 |
      |
      0
      awk: field separator xxxxxxxxxx... is too long
       source line 1
      qq r
      q
      0
      z bz
      0
      z b
      z
      z b
      z
      5
      1
      a b x
      b|
      450 201 450
      201
      500
      1 
      3 1
      0
      59 22 2 23 3 24 4 70 25 5 71 26 6 72 27 7 73 28 8 74 29 9 75 76 77 40 78 41 79 42 43 44 90 45 91 46 92 47 10 93 48 11 94 49 12 95 13 96 14 97 60 15 98 61 16 99 62 17 100 63 18 64 19 65 66 67 30 68 31 69 32 33 34 80 35 81 36 82 37 83 38 84 39 85 86 87 50 88 51 89 52 53 54 55 56 57 20 58 21 1 
      22 23 24 25 26 27 28 29 90 91 92 93 94 95 96 97 98 99 100 30 31 32 33 34 35 36 37 38 39 0 1 2 3 4 5 6 7 8 9 40 41 42 43 44 45 46 47 48 49 50 51 52 53 54 55 56 57 58 59 60 61 62 63 64 65 66 67 68 69 70 71 72 73 74 75 76 77 78 79 10 11 12 13 14 15 16 17 18 19 80 81 82 83 84 85 86 87 88 89 20 21 
      50 50
      out awk: log argument out of domain
       source line 1
      end
      bawk: division by zero
       source line 1
      ae
      awk: extra } at line 1
       context is
      	BEGIN { print 1 >>>  }} <<< 
      awk: syntax error at line 1
      	extra }
      awk: bailing out at line 1
      awk: extra } at line 1
       context is
      	BEGIN { print 1 >>>  }} <<< 
      awk: syntax error at line 1
      	extra }
      awk: bailing out at line 2
      """

  @FOG_RC_RUN_324
  Scenario: awk's program from standard input and files that end in an error, names and escapes at their edges, $ in functions, carriage returns, bytes the grammar has no token for, loops and break, pat,pat's limit, its stack's depth and a number pushed back too far
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      echo 'BEGIN { print 1' >pe; awk -f pe
      echo 'BEGIN { print "stdin" }' | awk -f -
      awk 'BEGIN { x = $'
      awk 'BEGIN { abcnt = 7; print abc'
      echo r | awk 'BEGIN { abcnt = 7 } abc'
      awk '.'
      awk 'BEGIN { _x = 1; print _x }'
      awk 'BEGIN { print 1 & 1 }'
      echo 'x y' | awk 'function f(a, b) { return $a $b } { i = 1; print f(2, 1), $i }'
      echo 'x y' | awk 'function g() { return $x } { x = 2; print g() }'
      echo a | awk '{ print $zz; print zz "|" }'
      awk 'BEGIN { printf "%s", "\23\100\118" }' | xd -c
      awk 'BEGIN { print length("\xaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa") }'
      awk -safe 'BEGIN { "echo no" | getline x }'
      awk 'BEGIN { x = "b"; s = "abc"; sub(x, "X", s); print s; t = "abc"; gsub(x "|c", "Y", t); print t }'
      awk 'function f(a, a, a) { }'
      awk 'BEGIN { x[1] = 1 } function x () { } END { x[2] = 2 }'
      awk 'function f(f) { } END { f[1] = 1 }'
      awk 'BEGIN { x = 1 @ 2 }'
      awk 'BEGIN { printf "BEGIN { x = 1 %c }\n", 127 > "pdel" }'; awk -f pdel
      awk 'BEGIN { printf "BEGIN { x = 1 \\\r\n+ ; }\n" > "pcr" }'; awk -f pcr
      awk 'BEGIN { printf "BEGIN { x = 1 \\\r\n+ 2; print x }\n" > "pcr2" }'; awk -f pcr2
      awk 'BEGIN { while (0) ; break }'
      awk 'BEGIN { do ; while (0); break }'
      awk 'BEGIN { for (i = 0; i < 1; i++) ; break }'
      awk 'BEGIN { for (;;) break; break }'
      awk 'BEGIN { for (k in a) ; break }'
      awk 'BEGIN { for (i = 0; i < 50; i++) print "NR==1,NR==2" > "pp50"; print "NR==1,NR==2" > "pp51" }'
      cat pp50 >>pp51; awk -f pp50 </dev/null; echo 50 ok; awk -f pp51 </dev/null
      for(n in 142 143) awk -v 'n='^$n 'BEGIN { for (i = 0; i < n; i++) { l = l "("; r = r ")" }; print "BEGIN { x = " l 1 r " }" > ("pd" n) }'
      for(n in 142 143) { echo $n; awk -f pd^$n }
      awk 'BEGIN { print "BEGIN {" > "pw"; for (i = 0; i < 47; i++) print "x = 1" > "pw"; print "    x = 1e y = ; }" > "pw" }'; awk -f pw
      awk 'BEGIN { x = 1eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee }'
      """
    Then it prints
      """
      awk: syntax error at line 2
       context is
      	 >>>  <<< 
      awk: illegal statement at line 2
      	missing }
      stdin
      awk: yacc stack overflow at line 1
       context is
      	BEGIN { x = >>>  $$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$$ <<< 
      	missing }
      awk: syntax error at line 1
       context is
      	 >>>  <<< 
      awk: illegal statement at line 1
      	missing }
      r
      awk: syntax error at line 1
       context is
      	 >>> . <<< 
      awk: bailing out at line 1
      1
      awk: syntax error at line 1
       context is
      	BEGIN { print 1 >>>  & <<<  1 }
      awk: illegal statement at line 1
      yx x
      y
      awk: illegal field $(), name "zz"
       input record :1
       source line 1
      0000000  13  @ \t  8
      0000004 
      0
      awk: cmd | getline is unsafe at line 1
       context is
      	BEGIN { "echo no" | getline x >>>  } <<< 
      aXc
      aYY
      awk: duplicate argument a at line 1 in function f
       context is
      	function f(a, >>>  a <<< , a) { }
      awk: syntax error at line 1 in function f
      awk: bailing out at line 1 in function f
      awk: x is an array, not a function at line 1
       context is
      	BEGIN { x[1] = 1 } function >>>  x <<<  () { } END { x[2] = 2 }
      awk: syntax error at line 1 in function x
      awk: bailing out at line 1 in function x
      awk: `f' is both function name and argument name at line 1
       context is
      	function f(f) { >>>  } <<< 
      awk: syntax error at line 1
       context is
      	BEGIN { x = 1 >>>  @ <<< 
      awk: illegal statement at line 1
      awk: syntax error at pdel:1
       context is
      	BEGIN { x = 1 >>>   <<< 
      awk: illegal statement at pdel:1
      awk: syntax error at pcr:3
       context is
      	+ >>>  ; <<< 
      awk: illegal statement at pcr:3
      3
      awk: break illegal outside of loops at line 1
       context is
      	BEGIN { while (0) ; break >>>  } <<< 
      awk: break illegal outside of loops at line 1
       context is
      	BEGIN { do ; while (0); break >>>  } <<< 
      awk: break illegal outside of loops at line 1
       context is
      	BEGIN { for (i = 0; i < 1; i++) ; break >>>  } <<< 
      awk: break illegal outside of loops at line 1
       context is
      	BEGIN { for (;;) break; break >>>  } <<< 
      awk: break illegal outside of loops at line 1
       context is
      	BEGIN { for (k in a) ; break >>>  } <<< 
      50 ok
      awk: limited to 50 pat,pat statements at pp51:52
       context is
      	NR==1,NR==2 >>> 
       <<< 
      142
      143
      awk: yacc stack overflow at pd143:1
       context is
      	BEGIN { x = >>>  (((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((1) <<< 
      awk: syntax error at pw:49
       context is
      	 y >>>  = <<<  ; }
      awk: illegal statement at pw:50
      awk: pushed back too much:  eeeeeeeeeeeeeeeeeee...
       source line 1
       context is
      	BEGIN { x = >>>  1ee <<< eeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeeee }
      """

  @FOG_RC_RUN_325
  Scenario: awk's standard input by name, pipes waited for, fields and records rebuilt when executed, END's jumps, functions' arguments, locals and arrays made in them, getline's flushes and values, printf's redirections and arguments, regular expressions converted, its own pipes, fflush and its seeds
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      echo 10 >n10; echo q >pr
      echo q | awk 'BEGIN { getline x < "/dev/stdin"; print x }'
      awk 'BEGIN { print "x" | "sleep 1; cat" }'; echo after
      echo '1 2' | awk '{ $0 = "a b"; x = $1; print (x < 5) }'
      echo 1 | awk '{ $1 = 5; print ($0 < 10) }'
      awk 'END { next }' </dev/null
      awk 'END { nextfile; print "nf" }' </dev/null
      awk 'function u(a,b,c,d,e,f,g,h,i,j,k,l,m,n,o,p,q,r,s,t,v,w,x,y,z,a1) { return 1 } BEGIN { print u(1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24) }'
      awk 'function u(a,b,c,d,e,f,g,h,i,j,k,l,m,n,o,p,q,r,s,t,v,w,x,y,z,a1) { return 1 } BEGIN { print u(1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25) }'
      awk 'function f(a, l) { return l "|" } BEGIN { print f(1) }'
      awk 'function g(a) { a[1] = 5; a[2] = 6 } function h(b) { return length(b) } BEGIN { g(x); print length(x), h(x); x = 1 }'
      echo 'a   b' | awk 'function f(a) { a = "q" } { f($1); print }'
      echo 'a b' | awk 'function f(a) { $2 = "y"; a = "q" } { f($0); print }'
      awk 'function f() { return "10" } BEGIN { print (f() < 9) }'
      awk 'BEGIN { printf "a"; "echo b >[1=2]; echo c" | getline x; print x }' >[2=1]
      awk 'BEGIN { getline < "n10"; print ($0 < 9) }'
      awk 'BEGIN { v = "keep"; getline v; print v }' </dev/null
      awk 'function d(a) { delete a; return a } BEGIN { print d(1) }'
      awk 'function h(b) { return length(b) } BEGIN { a[1]; delete a; print length(a), h(a) }'
      awk 'function t(a) { return (1 in a) } BEGIN { print t(z) }'
      awk 'BEGIN { print match("abc", /x*/), RSTART, RLENGTH; print (substr("", 1) == 0) }'
      echo a | awk '{ print $("abc") }'
      awk 'BEGIN { printf "a%5" }'; echo
      awk 'BEGIN { printf "%s\n", "a", x++; print x; printf ""; print "ok" }'
      awk 'BEGIN { printf "r\n" > "pf"; close("pf"); getline l < "pf"; print l }'
      awk 'BEGIN { printf "a" > "/fd/1"; print "b" }'
      awk 'BEGIN { a[1]; x = a }'
      awk 'BEGIN { x = -8; x ^= 0.5; print x }'
      awk 'function s(a) { n = split("x y", a); return a[2] } BEGIN { print s(z) }'
      awk 'function s(a) { split("x", a); return a "" } BEGIN { print s(z) }'
      awk 'BEGIN { split("10 x", a); print (a[1] < 9); n = split("a,", b, /,/); print n, b[2] "|" }'
      echo a | awk '{ i = 0; while (i++ < 3) { print i; next } }'
      awk 'BEGIN { do { print i++; break } while (i < 3) }'
      awk 'FNR == 1 { i = 0; do { print FILENAME, i++; nextfile } while (i < 3) }' n10 pr
      echo a | awk '{ do { print i++; next } while (i < 3) }'
      awk 'function fi(a) { for (k in a) n++; return n + 0 } BEGIN { print fi(1) }'
      echo a | awk '{ a[1]; a[2]; for (k in a) { print "k"; next } }'
      awk 'BEGIN { ORS = ""; print "a"; OFS = ""; print "b", "c" }'; echo
      awk 'BEGIN { print "x" > "pw2"; r = (getline l < "pw2"); print r, l }'
      awk 'BEGIN { getline l < "pr"; print "y" > "pr"; print l }'
      awk 'BEGIN { print "x" > "pw3"; getline l < "n10"; print fflush("pw3"), fflush("n10"), fflush("pr") }'
      awk 'BEGIN { close("/dev/stdin"); print "x" > "pz"; close("pz"); getline l < "pz"; print l }'
      awk 'BEGIN { printf "a"; print "b" > "/fd/1" }'
      awk 'BEGIN { print "x" >> "/nonesuch/f" }'
      awk 'BEGIN { print "x" >> "newf"; close("newf"); getline l < "newf"; print l }'
      awk 'BEGIN { print "y" >> "pz3" }' <[0=]; cat pz3
      awk 'BEGIN { print "" > "/fd/1"; printf "a"; fflush(); print "b" > "/fd/1" }'
      awk 'BEGIN { s = "q"; sub(/q/, "\\\\x&", s); print s }'
      awk 'BEGIN { print ("ab" ~ /a()b/), ("-" ~ /[-a]/), ("b" ~ /[-a]/), ("-" ~ /[^-a]/), ("b" ~ /[^-a]/) }'
      awk 'BEGIN { print ("[" ~ /[[a]/), ("[" ~ /[^[a]/), ("b" ~ /[^[a]/), match("a", /[]()a/), ("(" ~ /[x()]/) }'
      awk 'BEGIN { print ("a" ~ /x[]/), ("x" ~ /x[]/), ("x]" ~ /x[]]/) }'
      awk 'BEGIN { for (i = 0; i < 511; i++) r = r "a"; print ("a" ~ r); print ("a\t" ~ (r "\\t")) }'
      awk 'BEGIN { for (i = 0; i < 510; i++) r = r "a"; print ("a\t" ~ (r "\\t")); print ("a" ~ (r "aa")) }'
      awk 'BEGIN { print ("J" ~ /\x4a/), ("é" ~ /^\x0e9$/), ("ẞa" ~ /^\x1e9ea$/), ("J" ~ /\x4'^A^'/), ("K" ~ /\x4b/) }'
      awk 'BEGIN { print ("?" ~ /^\77$/), ("x" ~ /^\170$/), ("A" ~ /^\101$/), ("\0018" ~ /^\18$/), ("\0118" ~ /^\118$/) }'
      awk 'BEGIN { print ("é" ~ /\é/), ("a" ~ /\é/); r = "\\\200"; print ("\200" ~ r) }'
      awk 'BEGIN { n = split("abc", a, /x*/); print n, a[1] }'
      awk 'BEGIN { for (i = 0; i < 21; i++) print "x" | ("cat >/dev/null # " i) }'
      awk 'BEGIN { print "a" | "cat"; print "b" | "sort"; close("cat"); close("sort") }'
      awk 'BEGIN { "echo $0" | getline x; print x; system("echo $0") }'
      awk 'BEGIN { print "p" | "cat"; close("cat"); "echo a" | getline; system(""); close("echo a") }'
      awk 'BEGIN { srand(-5); a = rand(); srand(0); b = rand(); srand(2147483647); c = rand(); print a, b, c }'
      awk -v 'p='^$pid 'BEGIN { print "junk" > ("/proc/" p "/ctl") }' >[2=1] | sed 's/[0-9]+/N/'
      awk -v 'p='^$pid 'BEGIN { printf "junk" > ("/proc/" p "/ctl"); close("/proc/" p "/ctl") }' >[2=1] | sed 's/[0-9]+/N/'
      awk -v 'p='^$pid 'BEGIN { printf "%9000s", "j" > ("/proc/" p "/ctl") }' >[2=1] | sed 's/[0-9]+/N/'
      echo '1 2' | awk '{ a[($0 = "5 6")] += $1; for (k in a) print k, a[k] }'
      echo '1 2' | awk '{ a[($1 = 7)] += $0; for (k in a) print k, a[k] }'
      echo 'a b c' | awk '{ NF = 1; $1 = "x"; $0 = "p"; print $2 "|" $3 }'
      echo 'a b c' | awk '{ NF = 1; $1 = 5; $0 = "p"; print $2 "|" $3 }'
      echo 'a b' | awk '{ $5 = "x"; NF = 2; $4 = "y"; $7 = "z"; print; print $5 "|" }'
      awk 'BEGIN { for (i = 1; i <= 450; i++) printf "ab%d", i; print "" }' | awk -F ab '{ print NF, $451 }'
      echo 1e-999 | awk '{ print ($1 == 0), ($1 < 1) }'
      """
    Then it prints
      """
      q
      x
      after
      0
      0
      awk: illegal break, continue, next or nextfile from END
       source line 1
      1
      awk: function u has 51 arguments, limit 50
       source line 1
      |
      2 2
      awk: can't assign to x; it's an array name.
       source line 1
      a   b
      a y
      1
      ab
      c
      0
      keep
      1
      0 0
      0
      1 1 0
      0
      awk: illegal field $(abc), name "abc "
       input record :1
       source line 1
      awk: weird printf conversion %5
       source line 1
      awk: not enough args in printf(a%5)
       source line 1

      a
      1
      ok
      r
      ab
      awk: can't read value of a; it's an array name.
       source line 1
      1
      awk: pow argument out of domain
       source line 1
      y
      0
      0
      2 |
      1
      0
      n10 0
      pr 0
      0
      0
      k
      abc
      1 x
      q
      0 -1 -1
      x
      ab
      awk: can't open file /nonesuch/f
       source line 1
      x
      y

      ab
      \\xq
      1 1 0 0 1
      1 0 1 1 1
      0 1 1
      0
      awk: regular expression too big
       source line 1
      0
      awk: regular expression too big
       source line 1
      1 1 1 1 1
      1 1 1 1 1
      1 0
      1
      1 abc
      awk: can't open file cat >/dev/null # 20
       source line 1
      a
      b
      /rc/lib/rcmain
      /rc/lib/rcmain
      p
      0.255247 0.183204 0.183204
      awk: write error on /proc/N/ctl
       source line N
      awk: i/o error occurred closing /proc/N/ctl
       source line N
      5 6 5
      7 7
      |
      |
      a b  y   z
      |
      451 450
      0 0
      """

  @FOG_RC_RUN_326
  Scenario: awk's context of an error at the end of its 300 bytes, and its output written before an overflow traps it, and a name that ends the program at its buffer's end
    Given 9front's eprint reads past its buffer there, and its trap gives its registers' addresses, and its gettok reads a name the program's end cut short at its buffer's end on past it, so this runs on Fog alone
    When rc runs the script
      """
      awk 'BEGIN { x =                                                                                                                                                                                                                                                                                                ; }'
      awk 'BEGIN { printf "before"; x = 2^2000 }'
      awk 'BEGIN { x = /b
      y = 1 }' </dev/null
      awk 'END { for (k in SYMTAB) if (k ~ /^qq/) print k } qqqqqqq' </dev/null
      """
    Then it prints
      """
      awk: syntax error at line 1
       context is
      	BEGIN { x =                                                                                                                                                                                                                                                                                                >>>  ; <<< 
      awk: illegal statement at line 1
      beforesys: fp: numeric overflow
      awk: newline in regular expression b... at line 2
       context is
      	BEGIN { x = /b >>> 
       <<< 
      qqqqqqq
      """

  @FOG_RC_RUN_327
  Scenario: awk's locals made arrays, a scalar deleted, strings returned, an array returned, classes and escapes at their edges, the commands of system and pipes, its seed's digits, writes that fail and its standard files closed
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      awk 'function f(a, l) { l[1] = 1; return l } BEGIN { print f(1) "|" }'
      awk 'function d(a) { delete a; return length(a) } BEGIN { print d(12) }'
      awk 'function f() { x = "10"; return x } function g() { x = "10"; y = x + 0; return x } BEGIN { print (f() < 9), (g() < 9) }'
      awk 'function f(a) { a[1] = 1; return a } BEGIN { f(1) }'
      awk 'BEGIN { print ("_" ~ /[^-a]/), ("x" ~ /[^[]/), ("[" ~ /[^[]/), ("x" ~ /[^[^]/), ("a\nb" ~ /a\012b/), ("O" ~ /^\117$/) }'
      awk 'BEGIN { print "\x'^00000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000041bc^'" }'
      awk 'BEGIN { system("echo e >/dev/null"); print "after" }'
      awk 'BEGIN { "echo a" | getline; system("sleep 1"); close("echo a"); print "closed" }'
      awk 'BEGIN { for (i = 0; i < 3; i++) printf "%.12f ", rand(); srand(-5); printf "%.12f\n", rand() }'
      awk -v 'p='^$pid 'BEGIN { print sprintf("%40000s", "j") > ("/proc/" p "/ctl") }' >[2=1] | sed 's/[0-9]+/N/'
      awk -v 'p='^$pid 'BEGIN { while (i++ < 8000) s = s "junk "; printf "%s", s > ("/proc/" p "/ctl") }' >[2=1] | sed 's/[0-9]+/N/'
      awk -v 'p='^$pid 'BEGIN { OFS = sprintf("%40000s", "j"); print "a", system("echo side") > ("/proc/" p "/ctl") }' >[2=1] | sed 's/[0-9]+/N/'
      awk 'BEGIN { c = "echo c; sleep 1; echo b >[1=2]; echo d"; c | getline x; printf "a"; c | getline y; print x y }' >[2=1]
      awk 'BEGIN { print ("x*" ~ /^x[]$/), ("x]]" ~ /^x[]$/), ("x]" ~ /^x[]$/), ("x" ~ /^x[]$/), ("x[]" ~ /^x[]$/) }'
      awk 'BEGIN { "echo x" | getline; print "b" | "sleep 1; cat"; close("sleep 1; cat"); print "after"; close("echo x") }'
      awk 'BEGIN { close("/dev/stderr"); print "x" > "/fd/2" }'
      awk 'BEGIN { close("/dev/stdout"); printf "b" }'
      echo end
      """
    Then it prints
      """
      awk: bad type variable 16
       source line 1
      2
      1 0
      awk: bad type variable 16
       source line 1
      1 1 0 1 1 1
      Abc
      after
      closed
      0.748950596244 0.886943623729 0.486155997140 0.255247017848
      awk: write error on /proc/N/ctl
       source line N
      awk: write error on /proc/N/ctl
       source line N
      awk: write error on /proc/N/ctl
       source line N
      ab
      cd
      0 0 0 1 0
      b
      after
      x
      end
      """

  @FOG_RC_RUN_329
  Scenario: awk's program files, ARGV's files, /env's, and files closed by close, closed once read, $0 a number made a string and $0 rebuilt kept and emptied by a getline at the end, a name after a number's part, standard output whose flush failed closed at the end, and standard input's buffer kept by nextfile, dropped by close and read again past its end
    When rc runs the script
      """
      rm -rf /tmp/ak; mkdir /tmp/ak; cd /tmp/ak
      echo a >a; echo b >b
      echo 'END { e = ENVIRON["home"]; getline p < "/dev/pid"; f = "/proc/" p+0 "/fd"; while ((getline l < f) > 0) { if (l ~ /\/env\/|\/tmp\/ak\//) print l; n++ }; print "fds", (n > 3) }' >fd.awk
      awk -f fd.awk a b
      echo 'BEGIN { print "x" >> "ap"; close("ap"); print "y" > "wr"; close("wr"); getline q < "a"; close("a") }' >op.awk
      awk -f op.awk -f fd.awk </dev/null
      echo a | awk 'END { $0 = 5; x = $0 ""; getline; print $0 }'
      echo a b | awk 'END { $1 = "x"; y = $0; getline; print "[" $0 "]" }'
      awk 'END { for (k in SYMTAB) if (k ~ /^ee/) print k } 100ee' </dev/null
      awk 'BEGIN { printf "junk" }' >[2=1] >/proc/$pid/ctl
      echo 'a
      b
      c' | awk '{ print; nextfile } END { while ((getline l < "-") > 0) print "rest", l }'
      echo 'a
      b
      c' | awk 'NR == 1 { close("/dev/stdin") } { print }'
      echo 'a
      b
      c' | awk 'NR == 1 { getline x < "-"; print "x", x; close("-") } { print }'
      echo 'a
      b
      c' | awk 'BEGIN { getline x < "-"; close("-"); while ((getline y < "-") > 0) print "y", y; print "x", x }'
      echo a >g; awk 'BEGIN { while ((getline l < "-") > 0) print l; system("echo b >>g"); close("-"); while ((getline l < "-") > 0) print l }' <g
      echo a >g; awk 'BEGIN { while ((getline l < "-") > 0) print l; system("echo b >>g"); while ((getline l < "-") > 0) print l }' <g
      echo end
      """
    Then it prints
      """
      fds 1
      fds 1
      5
      []
      ee0
      a
      rest b
      rest c
      a
      x b
      a
      x a
      a
      b
      a
      end
      """
