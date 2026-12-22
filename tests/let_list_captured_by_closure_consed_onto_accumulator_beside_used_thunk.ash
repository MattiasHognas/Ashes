// expect: used! 1,12,123,1234, 3893
// The declining helper is used: called once, its result printed before the rest.
// Each iteration's closure over its let-bound list is consed onto the accumulator; every closure
// is called after the loop and 1,000 allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive go2 (i: Int) (acc: List(Unit -> Str)) =
    if i <= 0
    then acc
    else
        let xs = build(i)([])
        in
            go2(i - 1)((given (u: Unit) -> joinAll("")(xs)) :: acc)

let recursive runAll (fs: List(Unit -> Str)) (out: Str) =
    match fs with
        | [] -> out
        | f :: rest -> runAll(rest)(out + f(Unit) + ",")

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let kept = go2(4)([])

let total = noise(1000)(0)

runAll(kept)("") + " " + Ashes.Text.fromInt(total) |> Ashes.IO.print
