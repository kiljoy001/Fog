;; Writes P when wasi:filesystem/preopens.get-directories yields an empty list.
(module
  (import "wasi:filesystem/preopens" "get-directories" (func $dirs (param i32) (result i32)))
  (import "wasi:cli/stdout" "write" (func $write (param i32 i32) (result i32)))
  (memory (export "memory") 1 1)
  (data (i32.const 16) "P")
  (func (export "run")
    (if (i32.eqz (call $dirs (i32.const 1024)))
      (then (drop (call $write (i32.const 16) (i32.const 1)))))))
