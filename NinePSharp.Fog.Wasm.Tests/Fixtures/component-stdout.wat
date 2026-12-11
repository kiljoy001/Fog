;; Component core module that writes "hello" through the WASI 0.2 stdout interface.
(module
  (import "wasi:cli/stdout" "write" (func $write (param i32 i32) (result i32)))
  (memory (export "memory") 1 1)
  (data (i32.const 16) "hello")
  (func (export "run")
    (drop (call $write (i32.const 16) (i32.const 5)))))
