// expect: 12 1 12 2893|123 12 123 2893
// A loop returns, after one iteration and through a generic identity, a let-bound closure
// argument its caller still holds; both are run after 1,000 further allocations. Beside a used
// declining thunk.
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
    then same(b)
    else
        let next =
            i + 2
            |> mk
            |> same
        in go2(i - 1)(next)(a)

let run (k: Int) =
    (let first =
        k
        |> mk
        |> same
    in
        let second =
            k + 1
            |> mk
            |> same
        in
            let z = go2(1)(second)(first)
            in
                let count =
                    noise(Ashes.Text.byteLength(usedThunk(0)) + 995)
                in z(Unit) + " " + first(Unit) + " " + second(Unit) + " " + Ashes.Text.fromInt(count))

run(1) + "|" + run(2) |> Ashes.IO.print
