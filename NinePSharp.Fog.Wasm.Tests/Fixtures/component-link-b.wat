;; Second core module: its own memory, imports the first module's add, and exports run.
(module
  (import "0" "add" (func $add (param i32 i32) (result i32)))
  (memory (export "memory") 1 1)
  (func (export "run")
    (drop (call $add (i32.const 1) (i32.const 2)))))
