;; Grows memory by a page, then reads into a buffer on the new page and writes it out: the host
;; must take the current memory base for the second call, not one from before the growth.
(module
  (import "wasi_snapshot_preview1" "fd_read" (func $fd_read (param i32 i32 i32 i32) (result i32)))
  (import "wasi_snapshot_preview1" "fd_write" (func $fd_write (param i32 i32 i32 i32) (result i32)))
  (memory (export "memory") 1 2)
  (data (i32.const 0) "\00\00\01\00\05\00\00\00")
  (func (export "_start")
    (drop (memory.grow (i32.const 1)))
    (drop (call $fd_read (i32.const 3) (i32.const 0) (i32.const 1) (i32.const 8)))
    (drop (call $fd_write (i32.const 1) (i32.const 0) (i32.const 1) (i32.const 12)))))
