// A let-bound record holding the loop parameter is consed onto the next iteration's list while the
// parameter is replaced; every record is read after 1,000 further allocations.
// expect: 4895 1000 1000
type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

type Wrap =
    | inner: Context
    | tag: Str

let nameOf (context: Context) =
    match context.registry with
        | Registry { names = names } ->
            match names with
                | [] -> "none"
                | first :: _ -> first

let keep (context: Context) (i: Int) = Wrap(inner = context, tag = "t" + Ashes.Text.fromInt(i))

let fresh (i: Int) = Registry(names = ["r" + Ashes.Text.fromInt(i), "s" + Ashes.Text.fromInt(i)])

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive drive (registry: Registry) (acc: List(Context)) (i: Int) =
    if i == 0
    then acc
    else
        let context = Context(registry = registry, depth = i)
        in
            drive(fresh(i))(context :: acc)(i - 1)

let cs =
    drive(fresh(5000))([])(1000)

let junk = build(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(cs
|> Ashes.Collection.List.map(nameOf)
|> Ashes.Text.join(",")
|> Ashes.Text.byteLength) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(cs)) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
