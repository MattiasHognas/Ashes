// expect: used! <<<1>>> 2893
// Each iteration hands a fresh closure over the newer closure parameter through a generic identity
// and carries the newer one on as the older; the loop returns the older, run by the caller after
// 1,000 further allocations.
// Beside a used declining thunk, called once and printed first.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let recursive rev xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> rev(rest)(x :: acc)

let same x = x

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let recursive go2 (i: Int) (a: Unit -> Str) (b: Unit -> Str) =
    if i <= 0
    then b
    else
        let next =
            same(given (u: Unit) -> "<" + a(u) + ">")
        in go2(i - 1)(next)(a)

let kept =
    2
    |> mk
    |> same
    |> go2(4)(1
    |> mk
    |> same)

let count = noise(1000)

kept(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
