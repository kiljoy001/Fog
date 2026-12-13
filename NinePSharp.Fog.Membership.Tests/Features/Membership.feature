Feature: Orleans membership over the shared fogmember-v1 table

  The owner-signed chain admission decides who may join. Status, generation, suspect
  votes and IAmAlive live in the control host's shared table. This first slice injects
  the admission set; no chain, silo or real host is involved.

  Background:
    Given a control host with an admitted silo "one" at "127.0.0.1:11111:1"
    And the membership table is initialized

  @FOG_MEMBER_001
  Scenario: An admitted silo joins and is read back with its row etag
    When silo "one" joins with status "Joining"
    Then reading silo "one" returns its entry with a row etag

  @FOG_MEMBER_002
  Scenario: An admitted silo that has not joined has no invented entry
    Then reading silo "one" returns no entry and version 0

  @FOG_MEMBER_003
  Scenario: An unadmitted silo cannot join
    Given an unadmitted silo "two" at "127.0.0.1:22222:2"
    When silo "two" joins with status "Joining"
    Then the join is refused as unadmitted

  @FOG_MEMBER_004
  Scenario: A heartbeat moves only the alive time
    Given silo "one" has joined
    When silo "one" sends a heartbeat
    Then the table version and row etag are unchanged
    And the alive time is the heartbeat time

  @FOG_MEMBER_005
  Scenario: Cleanup removes only an old dead row
    Given silo "one" is "Dead" since 10 days ago
    And an active silo "three" joined 10 days ago
    When cleanup runs before 5 days ago
    Then only silo "one" is removed

  @FOG_MEMBER_006
  Scenario: Delete-all clears rows but keeps admissions
    Given silo "one" has joined
    When the table is deleted for its cluster
    Then the table has no rows
    And silo "one" is still admitted

  @FOG_MEMBER_007
  Scenario: Gateways include only active admitted rows with a proxy port
    Given silo "one" is active with proxy port 6000
    And silo "two" is admitted and created with proxy port 6001
    And an unadmitted silo "four" is active with proxy port 6002
    When the gateway list is read
    Then only silo "one" is a gateway
