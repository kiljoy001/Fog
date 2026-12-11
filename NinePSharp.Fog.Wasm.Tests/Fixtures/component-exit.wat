;; Exits with status 3 through wasi:cli/exit.
(module
  (import "wasi:cli/exit" "exit" (func $exit (param i32)))
  (memory (export "memory") 1 1)
  (func (export "run")
    (call $exit (i32.const 3))))
