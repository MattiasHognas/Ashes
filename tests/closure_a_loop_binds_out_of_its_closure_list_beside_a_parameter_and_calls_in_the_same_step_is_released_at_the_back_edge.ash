// expect: 12500858683
// A loop binding, at every step, a closure out of its closure list beside a closure parameter or
// a closure literal, and calling it before going on: the join is not the loop's result, so the
// closure the arm retained is the loop's own and is released at the back edge and at the exit.
// Fresh closures per step, 0 to 4 steps in 1,000 rounds and 100,000 steps.
let mk (n: Int) =
    (let s = Ashes.Text.fromInt(n) + "m"
    in
        given (u: Int) -> Ashes.Text.byteLength(s) + u)

let recursive loop (i: Int) (acc: Int) (fs: List(Int -> Int)) (d: Int -> Int) =
    if i <= 0
    then acc
    else
        let g =
            match fs with
                | f :: _ -> f
                | [] -> d
        in
            loop(i - 1)(acc + g(i))(if i % 2 == 0
            then [mk(i)]
            else [])(d)

let recursive lit (i: Int) (acc: Int) (fs: List(Int -> Int)) =
    if i <= 0
    then acc
    else
        let g =
            match fs with
                | f :: _ -> f
                | [] ->
                    given (u: Int) -> u + i
        in
            lit(i - 1)(acc + g(i))(if i % 2 == 0
            then [mk(i)]
            else [])

let recursive rounds (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        rounds(i - 1)(acc + loop(i % 5)(0)([mk(i)])(mk(i + 1)) + lit(i % 5)(0)([mk(i)]))

rounds(1000)(0) + loop(100000)(0)([])(mk(3)) + lit(100000)(0)([])
|> Ashes.Text.fromInt
|> Ashes.IO.print
