#!/bin/bash
cd /home/mattias/Documents/source/Ashes/.claude/worktrees/r30-design
R=work/results; mkdir -p $R
v() { tag=$1; list=$2; shift 2; : > $R/$tag.txt; for t in $(cat $list); do env "$@" work/run1.sh work/s0 $t $tag >> $R/$tag.txt; done; }
v h-base work/hand.txt X=0
v h-prog work/hand.txt XP_GRC_PROG=1
v h-progfn work/hand.txt XP_GRC_PROG=1 XP_GRC_FN=1
v h-post work/hand.txt XP_POSTONLY=1
v h-prog-p work/hand.txt XP_GRC_PROG=1 ASHES_RC_POISON=1
v h-progfn-p work/hand.txt XP_GRC_PROG=1 XP_GRC_FN=1 ASHES_RC_POISON=1
v h-post-p work/hand.txt XP_POSTONLY=1 ASHES_RC_POISON=1
v h-base-p work/hand.txt ASHES_RC_POISON=1
v a-base work/async.txt X=0
v a-coro work/async.txt XP_GRC_CORO=1
v a-coroasync work/async.txt XP_GRC_CORO=1 XP_GRC_ASYNCFN=1
v a-base-p work/async.txt ASHES_RC_POISON=1
v a-coro-p work/async.txt XP_GRC_CORO=1 ASHES_RC_POISON=1
v a-coroasync-p work/async.txt XP_GRC_CORO=1 XP_GRC_ASYNCFN=1 ASHES_RC_POISON=1
echo MATRIX DONE
