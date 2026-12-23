;; The environment writers are asked to write at the last bytes of memory; the helper must
;; answer an error or trap, not write outside memory or kill itself.
(module
  (import "wasi:cli/environment" "get-arguments" (func $args (param i32) (result i32)))
  (import "wasi:cli/environment" "get-environment" (func $env (param i32) (result i32)))
  (import "wasi:cli/environment" "initial-cwd" (func $cwd (param i32) (result i32)))
  (memory (export "memory") 1 1)
  (func (export "run")
    (drop (call $args (i32.const 65530)))
    (drop (call $env (i32.const 65530)))
    (drop (call $cwd (i32.const 65530)))))
