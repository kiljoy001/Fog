;; Writes x when a two-mebibyte random request is refused and R when it is wrongly served.
(module
  (import "wasi:random/random" "get-random-bytes" (func $random (param i32 i32) (result i32)))
  (import "wasi:cli/stdout" "write" (func $write (param i32 i32) (result i32)))
  (memory (export "memory") 1 1)
  (data (i32.const 16) "Rx")
  (func (export "run")
    (if (i32.eqz (call $random (i32.const 32) (i32.const 2000000)))
      (then (drop (call $write (i32.const 16) (i32.const 1))))
      (else (drop (call $write (i32.const 17) (i32.const 1)))))))
