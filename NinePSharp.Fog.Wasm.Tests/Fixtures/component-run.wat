;; A core module for the minimal component fixture: one memory and an exported run with no
;; parameters or results.
(module
  (memory (export "memory") 1 1)
  (func (export "run")))
