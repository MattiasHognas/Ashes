// expect: 1/12|123456/1|12345/123456|1234/12345|1231234 2893
// A loop passes a counted closure a callee builds over a fresh list, handed through a generic
// identity, to its next iteration; the earlier iteration's closure is released at the back edge
// where no successor can name it. Results read after 1,000 further allocations.
// The earlier closure is carried on in a second parameter. Beside an unused generic thunk.
let thunk f x =
    given (_u) -> f(x)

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

let recursive go2 (i: Int) (a: Unit -> Str) (b: Unit -> Str) (text: Str) =
    if i <= 0
    then text + a(Unit) + b(Unit)
    else
        let next =
            i + 2
            |> mk
            |> same
        in go2(i - 1)(next)(a)(text + a(Unit) + "/" + b(Unit) + "|")

let out =
    go2(4)(1
    |> mk
    |> same)(2
    |> mk
    |> same)("")

let count = noise(1000)

out + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
