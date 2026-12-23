;; Second core module: imports add from instance 5, while the component aliases instance 0's add.
(module
  (import "5" "add" (func $add (param i32 i32) (result i32)))
  (memory (export "memory") 1 1)
  (func (export "run") (drop (call $add (i32.const 1) (i32.const 2)))))
