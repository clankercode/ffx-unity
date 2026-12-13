#!/bin/bash
cd /data/projects/ffx-unity-wt/sensor-forward-test
R=.scratch/sensor-forward-test/review
F=native/ffx-unity-core/src/sensor.rs
tail --pid=379504 -f /dev/null
cp $F $R/sensor.rs.orig
sed -i '298s/read_with_always_sensor(source, update, always_sensor())/read_with_always_sensor(source, update, false)/' $F
git diff -- $F > $R/mutation-false.diff
tools/native.sh test linux -p ffx-unity-core sensor > $R/mutation-false.log 2>&1; echo "exit $?" >> $R/mutation-false.log
cp $R/sensor.rs.orig $F
git status --short native >> $R/restored.txt; echo RESTORED >> $R/restored.txt
