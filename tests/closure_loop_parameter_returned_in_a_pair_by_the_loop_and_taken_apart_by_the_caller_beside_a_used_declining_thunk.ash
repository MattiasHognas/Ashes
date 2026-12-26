// expect: 1123 11234 112 2893
// A loop returns its two closure parameters in a pair; the caller keeps one of them by a pattern,
// through a let or directly, and runs it after 1,000 further allocations. Beside a used declining
// thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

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
    then (a, b)
    else
        let next =
            i % 5 + 2
            |> mk
            |> same
        in go2(i - 1)(next)(a)

let firstOf (n: Int) (f: Unit -> Str) (g: Unit -> Str) =
    (let p = go2(n)(f)(g)
    in
        match p with
            | (x, _) -> x)

let secondOf (n: Int) (f: Unit -> Str) (g: Unit -> Str) =
    match go2(n)(f)(g) with
        | (_, y) -> y

let f =
    1
    |> mk
    |> same

let g =
    2
    |> mk
    |> same

let x0 = firstOf(0)(f)(g)

let x2 = firstOf(2)(f)(g)

let y1 = secondOf(1)(f)(g)

let y3 =
    secondOf(3)(given (u: Unit) -> "A")(given (u: Unit) -> "B")

let count =
    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)

x0(Unit) + x2(Unit) + " " + y1(Unit) + y3(Unit) + " " + f(Unit) + g(Unit) + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
