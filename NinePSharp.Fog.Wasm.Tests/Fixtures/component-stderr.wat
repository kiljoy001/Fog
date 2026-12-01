;; Writes err to descriptor 2 through wasi:cli/stderr.
(module
  (import "wasi:cli/stderr" "write" (func $error (param i32 i32) (result i32)))
  (memory (export "memory") 1 1)
  (data (i32.const 16) "err")
  (func (export "run")
    (drop (call $error (i32.const 16) (i32.const 3)))))
