// A let-bound record holds the loop parameter and an option of a record built from two more loop
// parameters; a part taken out by a call is kept as later state, another returned; both are read
// after 1,000 further allocations.
// expect: c1 r1 c3 r3 1000
type Registry =
    | names: List(Str)

type Mode =
    | cuts: List(Str)
    | key: Str

type Context =
    | registry: Registry
    | record: Maybe(Mode)
    | depth: Int

let fresh (i: Int) = Registry(names = ["r" + Ashes.Text.fromInt(i), "s" + Ashes.Text.fromInt(i)])

let modeOf (context: Context) =
    match context.record with
        | Some(mode) -> mode
        | None -> Mode(cuts = [], key = "none")

let firstOf (xs: List(Str)) =
    match xs with
        | [] -> "none"
        | x :: _ -> x

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive drive (registry: Registry) (cuts: List(Str)) (held: Mode) (i: Int) =
    if i == 0
    then
        let context = Context(registry = registry, record = Some(Mode(cuts = cuts, key = firstOf(registry.names))), depth = i)
        in (modeOf(context), held)
    else
        let context = Context(registry = registry, record = Some(Mode(cuts = cuts, key = firstOf(registry.names))), depth = i)
        in
            match modeOf(context) with
                | m ->
                    drive(fresh(i))(["c" + Ashes.Text.fromInt(i)])(if i % 2 == 0
                    then m
                    else held)(i - 1)

let result =
    drive(fresh(5000))(["c0"])(Mode(cuts = ["h"], key = "h"))(1000)

let junk = build(1000)([])

match result with
    | (a, b) ->
        Ashes.IO.print(firstOf(a.cuts) + " " + a.key + " " + firstOf(b.cuts) + " " + b.key + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
