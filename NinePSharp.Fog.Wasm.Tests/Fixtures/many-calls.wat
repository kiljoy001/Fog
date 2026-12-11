;; Makes 11 valid host calls, then exits zero. With a host-call limit of 10 the eleventh ends the
;; process with host-call-limit; with a limit of 12 it exits empty.
(module
  (import "wasi_snapshot_preview1" "random_get" (func $random_get (param i32 i32) (result i32)))
  (import "wasi_snapshot_preview1" "proc_exit" (func $proc_exit (param i32)))
  (memory (export "memory") 1 1)
  (func (export "_start")
    (local $i i32)
    (block $done
      (loop $again
        (br_if $done (i32.ge_u (local.get $i) (i32.const 11)))
        (drop (call $random_get (i32.const 16) (i32.const 4)))
        (local.set $i (i32.add (local.get $i) (i32.const 1)))
        (br $again)))
    (call $proc_exit (i32.const 0))))
