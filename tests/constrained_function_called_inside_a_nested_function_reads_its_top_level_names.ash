// expect: first 12 4.5 15
// A constrained function called inside a nested function that does not capture the top-level names
// it reads (a helper, a top-level value): the call compiles and reads the names of its definition
let helper left right = left == right

let compareWithFirst left right = helper(left)(right)

let check value =
    (let helper left right = left != right
    in compareWithFirst(value)(value) && !helper(value)(value))

let times = 3

let recursive repeatAdd total x n =
    if n <= 0
    then total
    else repeatAdd(total + x)(x)(n - 1)

let triple x = repeatAdd(x)(x)(times - 1)

let top = triple(5)

let run u =
    (let first =
        if check(42)
        then "first"
        else "second"
    in
        first + " " + Ashes.Text.fromInt(triple(4)) + " " + Ashes.Text.fromFloat(triple(1.5)))

Ashes.IO.print(run(Unit) + " " + Ashes.Text.fromInt(top))
