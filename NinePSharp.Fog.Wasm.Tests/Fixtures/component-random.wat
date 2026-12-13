;; Writes R when wasi:random/random.get-random-bytes succeeds for 16 bytes.
(module
  (import "wasi:random/random" "get-random-bytes" (func $random (param i32 i32) (result i32)))
  (import "wasi:cli/stdout" "write" (func $write (param i32 i32) (result i32)))
  (memory (export "memory") 1 1)
  (data (i32.const 16) "R")
  (func (export "run")
    (if (i32.eqz (call $random (i32.const 32) (i32.const 16)))
      (then (drop (call $write (i32.const 16) (i32.const 1))))
      (else (drop (call $write (i32.const 16) (i32.const 0)))))))
