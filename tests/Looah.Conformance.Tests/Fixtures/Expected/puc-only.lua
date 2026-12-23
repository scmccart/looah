-- The runner's fixture for a script with only a .puc (tools/record-conformance.sh): its uncaught error is lua5.1's.
print("recorded from PUC-Rio", 1 + 1)
error("uncaught")
