// expect: 11234567|1123456|12345612345|1234561234|1234123|1234 2893
// A loop passes a counted closure a callee builds over a fresh list, handed through a generic
// identity, to its next iteration; the earlier iteration's closure is released at the back edge
// where no successor can name it. Results read after 1,000 further allocations.
// Odd iterations pass the earlier closure on again. Beside an unused generic thunk.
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

let recursive go (i: Int) (acc: Unit -> Str) (text: Str) =
    if i <= 0
    then text + acc(Unit)
    else
        let next =
            i + 2
            |> mk
            |> same
        in
            let seen = acc(Unit) + next(Unit) + "|"
            in
                go(i - 1)(if i % 2 == 0
                then next
                else acc)(text + seen)

let out =
    go(5)(1
    |> mk
    |> same)("")

let count = noise(1000)

out + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
