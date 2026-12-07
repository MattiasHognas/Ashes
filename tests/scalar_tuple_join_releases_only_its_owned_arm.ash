// expect: 82
// A tuple-of-flags join mixes a borrowed parameter, a literal and another function's fresh result.
// Only the fresh result is released once it is copied into the arena. The parameter's own tuple
// is matched again after a thousand strings have been allocated.
let combineArms (left: (Bool, Bool)) (right: (Bool, Bool)) =
    match (left, right) with
        | ((leftQualifies, leftReturns), (rightQualifies, rightReturns)) -> (leftQualifies && rightQualifies, leftReturns || rightReturns)

let choose (kept: (Bool, Bool)) (n: Int) =
    if n > 50
    then kept
    else
        match n % 3 with
            | 0 -> (false, false)
            | 1 -> kept
            | _ -> combineArms(kept)((true, n > 5))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("x" + Ashes.Text.fromInt(n) :: acc)

let recursive loop (n: Int) (count: Int) =
    if n == 0
    then count
    else
        let kept = combineArms((n > 3, true))((true, n > 7))
        in
            match choose(kept)(n) with
                | (a, b) ->
                    let noise = churn(1000)([])
                    in
                        match kept with
                            | (c, _) ->
                                if a && b && c && noise > 0
                                then loop(n - 1)(count + 1)
                                else loop(n - 1)(count)

0
|> loop(100)
|> Ashes.IO.print
