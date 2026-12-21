// expect: 123 2893
// A loop hands its first closure parameter through a generic identity twice and passes it on in
// either parameter by turns beside a fresh closure through the identity; the older one is returned and
// run after 1,000 further allocations.
// Beside a used declining thunk.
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
    then b
    else
        let next =
            i + 2
            |> mk
            |> same
        in
            let o1 = same(a)
            in
                let o2 = same(o1)
                in
                    if i % 2 == 0
                    then go2(i - 1)(next)(o2)
                    else go2(i - 1)(o2)(next)

let kept =
    2
    |> mk
    |> same
    |> go2(5)(1
    |> mk
    |> same)

let count = noise(1000)

kept(Unit) + " " + Ashes.Text.fromInt(count + Ashes.Text.byteLength(usedThunk(0)) - 5) |> Ashes.IO.print
