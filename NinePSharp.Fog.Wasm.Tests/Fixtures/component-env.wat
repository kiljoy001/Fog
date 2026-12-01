;; Component core module exercising wasi:cli/environment over the helper: two arguments, at
;; least one environment pair, and no initial cwd. It writes A, E and C when each holds.
(module
  (import "wasi:cli/environment" "get-arguments" (func $args (param i32) (result i32)))
  (import "wasi:cli/environment" "get-environment" (func $env (param i32) (result i32)))
  (import "wasi:cli/environment" "initial-cwd" (func $cwd (param i32) (result i32)))
  (import "wasi:cli/stdout" "write" (func $write (param i32 i32) (result i32)))
  (memory (export "memory") 1 1)
  (data (i32.const 16) "AEC")
  (func (export "run")
    (if (i32.eq (call $args (i32.const 4096)) (i32.const 2))
      (then (drop (call $write (i32.const 16) (i32.const 1))))
      (else (drop (call $write (i32.const 16) (i32.const 0)))))
    (if (i32.gt_u (call $env (i32.const 8192)) (i32.const 0))
      (then (drop (call $write (i32.const 17) (i32.const 1))))
      (else (drop (call $write (i32.const 17) (i32.const 0)))))
    (if (i32.eq (call $cwd (i32.const 12288)) (i32.const 0))
      (then (drop (call $write (i32.const 18) (i32.const 1))))
      (else (drop (call $write (i32.const 18) (i32.const 0)))))))
