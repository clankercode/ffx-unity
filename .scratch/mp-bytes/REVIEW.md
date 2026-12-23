land with follow-ups
Reviewed: lane/mp-bytes 52dbc44e4 (base 9985f8177). Three review rounds, each reviewed and fixed by opus-5-6 at high effort,
run as the stepped review workflow █▆▄▂ mp-bytes-review.
Round 1 (f915941428c): fail, 1 major and 7 minors. The major: inflate rebuilt its code tables for every empty block.
  All 8 were fixed in round 1's fix commits 7f52b40fd, 511c038e4 and 4ee2f8ddc.
Round 2 (6530eefb7): fail, 1 major and 2 minors. The major: a hostile 36 KB stream took 4.6-5.1 ms at max 64 KiB.
  Fixed in 1989ff17b: table building is about 40% cheaper, and a block with its own codes needs 256 bytes written.
  That stream is now refused after 0.9 ms. Also fixed in 4e197b26e: a refused encode is charged for its text, and the
  motion_frame docs.
Round 3 (52dbc44e4): pass, 0 blockers, 0 majors, 3 minors (review-3.txt). The reviewer re-ran a wider filter:
  700 total, 699 passed, 0 failed, 1 skipped. ModBytesTests 54/54. check-test-filter and check-privacy were clean.

Follow-ups (minor, from review 3; not blocking):
1. ModInflate.cs:51 can refuse a valid stream from an unflushed zlib memLevel 1 encoder. The docs blame only frequent
   flushing; name small-memLevel encoders too.
2. ModJson.cs:128,283: about 1 in 10,000 random doubles comes out one last-place unit off when another client reads
   our JSON. f32 values and whole numbers up to 2^53 are exact.
3. ModHost.Api57.cs:62: the u64 range error names 9007199254740990 as the limit, but 2^53 is accepted. Text only.
