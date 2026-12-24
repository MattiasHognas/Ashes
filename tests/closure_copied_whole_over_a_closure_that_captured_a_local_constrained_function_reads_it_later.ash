// expect: 1111!2222!3333!4444!5555! 7777! 1111t11111t12222! 16000 5555! 4000
// A closure over another closure, returned whole through two functions. The inner closure captured
// a local function with a trait requirement (`acc + acc`), which is a closure of its own in the
// region of the function that declares it, so the counted copy a caller asks for shares it with the
// original. The copy is kept in a list, handed on by a loop as its state, applied and dropped each
// round, and read after thousands of further allocations: the region it reads is still there.
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let wrapped (n: Int) =
    (let pad = Ashes.Text.fromInt(n)
    in
        let recursive doubled acc k =
            if k <= Ashes.Text.byteLength(pad)
            then acc
            else doubled(acc + acc)(k - 1)
        in
            let made (n: Int) =
                let text = Ashes.Text.fromInt(n)
                in
                    given (u: Unit) -> doubled(text)(3)
            in
                let marked (n: Int) =
                    let f = made(n)
                    in
                        given (u: Unit) -> f(u) + "!"
                in marked(n))

let joined (n: Int) =
    (let recursive doubled acc k =
        if k <= 0
        then acc
        else doubled(acc + acc)(k - 1)
    in
        let made (n: Int) =
            let text = Ashes.Text.fromInt(n)
            in
                given (u: Unit) -> doubled(text)(2)
        in
            let tagged (g: Unit -> Str) (tag: Str) =
                given (u: Unit) -> doubled(g(u) + tag)(1)
            in
                let both (n: Int) =
                    let g = made(n)
                    in
                        let h = made(n + 1)
                        in
                            let f = tagged(g)("t" + Ashes.Text.fromInt(n))
                            in
                                given (u: Unit) -> f(u) + h(u) + "!"
                in both(n))

let recursive collected (i: Int) acc =
    if i == 0
    then acc
    else collected(i - 1)(wrapped(i) :: acc)

let recursive applied fs acc =
    match fs with
        | [] -> acc
        | f :: rest -> applied(rest)(acc + f(Unit))

let used (i: Int) =
    (let f = wrapped(i)
    in
        let junk = churn(200)([])
        in
            f(Unit) + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

let recursive lengths (i: Int) (acc: Int) =
    if i == 0
    then acc
    else
        lengths(i - 1)(acc + Ashes.Text.byteLength(used(i % 9 + 1)))

let recursive renewed (i: Int) (f: Unit -> Str) =
    if i == 0
    then f
    else
        Unit
        |> f
        |> Ashes.Text.byteLength
        |> wrapped
        |> renewed(i - 1)

let kept = collected(5)([])

let junk = churn(2000)([])

let one = wrapped(7)

let two = joined(1)

let state =
    renewed(2000)(given (u) -> "x")

let later = churn(2000)([])

Ashes.IO.print(applied(kept)("") + " " + one(Unit) + " " + two(Unit) + " " + Ashes.Text.fromInt(lengths(2000)(0)) + " " + state(Unit) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk) + Ashes.Collection.List.length(later)))
