;; fd_sync on descriptor 3, a directory preopen opened for reading, has nothing to commit and
;; succeeds without a provider call.
(module
  (import "wasi_snapshot_preview1" "fd_sync" (func $fd_sync (param i32) (result i32)))
  (import "wasi_snapshot_preview1" "proc_exit" (func $proc_exit (param i32)))
  (memory (export "memory") 1 1)
  (func (export "_start")
    (call $proc_exit (call $fd_sync (i32.const 3)))))
