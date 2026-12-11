;; First core module in the linked component: its own memory and an add function.
(module
  (memory (export "memory") 1 1)
  (func (export "add") (param i32 i32) (result i32)
    (i32.add (local.get 0) (local.get 1))))
