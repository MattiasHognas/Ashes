// expect: 47
// A function returns either a tuple-of-flags literal or another function's fresh tuple-of-flags
// result. The tuple holds no heap part, so its caller reads it as an arena value: after the join,
// the counted result is copied into the arena and released.
let combineArms (left: (Bool, Bool)) (right: (Bool, Bool)) =
    match (left, right) with
        | ((leftQualifies, leftReturns), (rightQualifies, rightReturns)) -> (leftQualifies && rightQualifies, leftReturns || rightReturns)

let pick (n: Int) =
    if n > 50
    then (true, false)
    else combineArms((n > 3, true))((true, n > 5))

let recursive loop (n: Int) (count: Int) =
    match pick(n) with
        | (a, b) ->
            if n == 0
            then count
            else
                if a && b
                then loop(n - 1)(count + 1)
                else loop(n - 1)(count)

0
|> loop(100)
|> Ashes.IO.print
