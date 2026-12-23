# Spec Delta

## ADDED Requirements

### Requirement: Buffering modes are honoured
The system SHALL make what a script writes visible to the file's other handles at each write after `setvbuf("no")` and at each line's end after `setvbuf("line")`, and SHALL report a failed flush as the write's failure.

#### Scenario: Line buffering
- **WHEN** a script calls `f:setvbuf("line")`, writes `x` and then `a\n`, and reads the file through a second handle after each write
- **THEN** the second handle sees nothing after the first write and `xa\n` after the second
