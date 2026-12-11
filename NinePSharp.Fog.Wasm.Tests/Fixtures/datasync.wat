;; Opens "out" under descriptor 3, writes "kept", and exits with fd_datasync's errno: 0 where the
;; file server commits it, 58 (NOTSUP) where it does not.
(module
  (import "wasi_snapshot_preview1" "path_open" (func $path_open (param i32 i32 i32 i32 i32 i64 i64 i32 i32) (result i32)))
  (import "wasi_snapshot_preview1" "fd_write" (func $fd_write (param i32 i32 i32 i32) (result i32)))
  (import "wasi_snapshot_preview1" "fd_datasync" (func $fd_datasync (param i32) (result i32)))
  (import "wasi_snapshot_preview1" "proc_exit" (func $proc_exit (param i32)))
  (memory (export "memory") 1 1)
  (data (i32.const 0) "\10\00\00\00\04\00\00\00")
  (data (i32.const 16) "kept")
  (data (i32.const 20) "out")
  (func (export "_start")
    (local $fd i32)
    (drop (call $path_open (i32.const 3) (i32.const 0) (i32.const 20) (i32.const 3) (i32.const 9) (i64.const 81) (i64.const 0) (i32.const 0) (i32.const 100)))
    (local.set $fd (i32.load (i32.const 100)))
    (drop (call $fd_write (local.get $fd) (i32.const 0) (i32.const 1) (i32.const 8)))
    (call $proc_exit (call $fd_datasync (local.get $fd)))))
