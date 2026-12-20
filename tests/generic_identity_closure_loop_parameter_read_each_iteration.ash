// expect: 1123456|12345612345|123451234|1234123|123 2893
// A counted closure a callee builds over a fresh list passes through a generic identity into a
// let read in the iteration and passed to the next as a loop parameter, which reads the previous
// one.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let mk (n: Int) =
    (let xs = build(n)([])
    in
        given (u: Unit) -> joinAll("")(xs))

let same x = x

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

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
            in go(i - 1)(next)(text + seen)

let out =
    go(4)(1
    |> mk
    |> same)("")

let count = noise(1000)

out + " " + Ashes.Text.fromInt(count) |> Ashes.IO.print
