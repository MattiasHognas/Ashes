// expect: entered|entered|entered|entered|entered|entered|v1=42v1=true v3=42v3=true 2893 v1=9v1=true,v2=9v2=true,v3=9v3=true,v4=9v4=true,v1=3v1=falsev3=3v3=false
// A partial application of a function that computes before it returns its next stage is kept by a
// closure that outlives the binding: made in a function called several times, and in the value of a
// top-level declaration. Each is called again after 1,000 further allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive joinAll acc xs =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(acc + x)(rest)

let noise (k: Int) =
    []
    |> build(k)
    |> joinAll("")
    |> Ashes.Text.length

let make (n: Int) =
    (let render =
        given (prefix) ->
            let _ = Ashes.IO.write("entered|")
            in
                given (value) -> prefix + Ashes.Trait.Show.show(value)
    in
        let pick _ = render("v" + Ashes.Text.fromInt(n) + "=")
        in
            let partial = pick(Unit)
            in
                given (i: Int) -> partial(i) + partial(i > 5))

let recursive keep (i: Int) (fs: List(Int -> Str)) =
    if i <= 0
    then fs
    else keep(i - 1)(make(i) :: fs)

let recursive runAll (fs: List(Int -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> runAll(rest)(acc + f(9) + ",")

let nested =
    (let render =
        given (prefix) ->
            let _ = Ashes.IO.write("entered|")
            in
                given (value) -> prefix + Ashes.Trait.Show.show(value)
    in
        let pick _ =
            render("v" + Ashes.Text.fromInt(noise(3)) + "=")
        in
            let partial = pick(Unit)
            in
                given (i: Int) -> partial(i) + partial(i > 5))

let a = make(1)

let fs = keep(4)([])

let k = noise(1000)

Ashes.IO.print(a(42) + " " + nested(42) + " " + Ashes.Text.fromInt(k) + " " + runAll(fs)("") + a(3) + nested(3))
