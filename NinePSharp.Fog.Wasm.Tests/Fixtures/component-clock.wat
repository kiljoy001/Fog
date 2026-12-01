;; Writes C when wasi:clocks/monotonic-clock.now is positive.
(module
  (import "wasi:clocks/monotonic-clock" "now" (func $now (result i64)))
  (import "wasi:cli/stdout" "write" (func $write (param i32 i32) (result i32)))
  (memory (export "memory") 1 1)
  (data (i32.const 16) "C")
  (func (export "run")
    (if (i64.gt_s (call $now) (i64.const 0))
      (then (drop (call $write (i32.const 16) (i32.const 1))))
      (else (drop (call $write (i32.const 16) (i32.const 0)))))))
