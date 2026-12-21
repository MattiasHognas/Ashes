// expect: s1123 3893 used!
// A closure handed to the next iteration over a let-bound record and list, returned by the loop after
// 150,000 iterations and called after 1,000 further allocations: the closure is counted and owns
// copies of its captures instead of staying in an arena its caller reclaims.
type Pair =
    | a: Int
    | b: Str

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive go1 (i: Int) (f: Unit -> Str) =
    if i <= 0
    then f
    else
        let r = Pair(a = i, b = "s" + Ashes.Text.fromInt(i))
        in
            let xs = build(3)([])
            in
                go1(i - 1)(given (u: Unit) -> r.b + joinAll("")(xs))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let kept =
    go1(150000)(given (u: Unit) -> "z")

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let total = noise(1000)(0)

Ashes.IO.print(kept(Unit) + " " + Ashes.Text.fromInt(total) + " " + usedThunk(Unit))
