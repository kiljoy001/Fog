@secstore2
Feature: auth/secstore2 keeps a user's files under one password, sealed with Monocypher's primitives
  secstore2 keeps secstore's model, a per-user store of files that factotum loads, with Argon2id
  for the key, XChaCha20-Poly1305 for each file and BLAKE2b for its digest. The store is
  <root>/<user>/<name>, and every file in it is under one password: put checks the password
  against a file already there and seals under that file's salt and epoch, and passwd seals
  every file under one new salt before installing any. A write moves the old file to .name.old
  before the new one takes its name, so a write cut short leaves the old file in use.

  Background:
    Given a Fog machine where glenda's secstore2 root is "/tmp/sc2"

  @SECSTORE2_003
  Scenario: A file put in the store is read back with its password
    When glenda puts "key proto=pass user=glenda !password=x" as "factotum" with the password "old pass"
    Then getting "factotum" with "old pass" prints "key proto=pass user=glenda !password=x"
    And verifying "factotum" with "old pass" prints "ok 39 bytes"
    And the store's directories are mode 0700 and "factotum" is mode 0600

  @SECSTORE2_003
  Scenario: A wrong password opens nothing
    Given glenda's store holds "factotum" under "old pass"
    When glenda gets "factotum" with "wrong"
    Then secstore2 fails with "secstore2: factotum: wrong password or corrupt file"

  @SECSTORE2_003
  Scenario: The digest needs no password
    Given glenda's store holds "factotum" under "old pass"
    When glenda asks for the digest of "factotum" with nothing on the console
    Then it prints the BLAKE2b-256 of the file in hex

  @SECSTORE2_003
  Scenario: put refuses to replace a file under another password
    Given glenda's store holds "factotum" under "old pass"
    When glenda puts "other" as "factotum" with the password "wrong"
    Then secstore2 fails with "secstore2: factotum: wrong password or corrupt file"
    And "factotum" is unchanged

  @SECSTORE2_003
  Scenario: put refuses a new file under another password than the store's
    Given glenda's store holds "factotum" under "old pass"
    When glenda puts "notes" as "notes" with the password "wrong"
    Then secstore2 fails
    And the store has no "notes"

  @SECSTORE2_003
  Scenario: A new file takes the store's salt and epoch
    Given glenda's store holds "factotum" under "old pass"
    When glenda puts "notes" as "notes" with the password "old pass"
    Then "notes" and "factotum" have the same salt
    And listing shows "notes  epoch 1  rev 1"

  @SECSTORE2_003
  Scenario: Replacing a file adds one to its revision and keeps its epoch
    Given glenda's store holds "factotum" under "old pass"
    When glenda puts "again" as "factotum" with the password "old pass"
    Then listing shows "factotum  epoch 1  rev 2"

  @SECSTORE2_003
  Scenario: The epoch never goes back
    Given glenda's store holds "factotum" under "old pass" at epoch 5
    When glenda puts "again" as "factotum" with the password "old pass" at epoch 4
    Then secstore2 fails with "secstore2: factotum: epoch is lower than the existing file's"

  @SECSTORE2_003
  Scenario: passwd seals every file under one new salt
    Given glenda's store holds "factotum" and "notes" under "old pass"
    When glenda changes the password from "old pass" to "new pass"
    Then it prints "re-encrypted factotum epoch 2" and "re-encrypted notes epoch 2"
    And "factotum" and "notes" open with "new pass" and not with "old pass"
    And "factotum" and "notes" have the same salt, not the one before

  @SECSTORE2_003
  Scenario: passwd with a wrong password changes nothing
    Given glenda's store holds "factotum" and "notes" under "old pass"
    When glenda changes the password from "wrong" to "new pass"
    Then secstore2 fails
    And "factotum" and "notes" are unchanged

  @SECSTORE2_003
  Scenario: The store's own files are not listed
    Given glenda's store holds "factotum" under "old pass"
    And the store's directory holds ".factotum.tmp.99"
    When glenda lists the store
    Then the listing names only "factotum"

  @SECSTORE2_003
  Scenario: A write cut short between its renames leaves the old file in use
    Given glenda's store holds "notes" under "old pass"
    And "notes" has been renamed ".notes.old", as a write cut short leaves it
    Then listing shows "notes  epoch 1  rev 1"
    And getting "notes" with "old pass" prints "notes"
    When glenda puts "notes" as "notes" with the password "old pass"
    Then the store has "notes" and no ".notes.old"

  @SECSTORE2_003
  Scenario: The first file of a new store asks for its password twice
    When glenda puts "x" as "factotum", typing "pw1" and then "pw2" on the console
    Then secstore2 fails with "secstore2: passwords do not match"
    And the store has no "factotum"
