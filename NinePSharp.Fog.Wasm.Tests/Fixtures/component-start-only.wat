;; A core module with the minimal _start entry and no run export.
(module
  (memory (export "memory") 1 1)
  (func (export "_start")))
