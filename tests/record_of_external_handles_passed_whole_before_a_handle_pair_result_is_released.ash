// A record of foreign handles passed whole to a helper returning a handle, in a function returning a
// pair of handles, is released at the end of its let: a pair of handles holds no Ashes closure.
// expect: 0
external type Cell
external calloc(Int, Int) -> Cell
external find(Cell, Int, Int) -> Cell = "memchr"
external diff(Cell, Cell, Int) -> Int = "memcmp"

let pick c n = find(c)(n)(1)

type Types =
    | a: Cell
    | b: Cell

let coreTypes c = Types(a = pick(c)(0), b = pick(c)(0))

let recursive declare c names =
    match names with
        | [] -> []
        | name :: rest ->
            let v = pick(c)(0)
            in (name, v) :: declare(c)(rest)

let recursive lookup name declared =
    match declared with
        | [] -> None
        | (n, v) :: rest ->
            if n == name
            then Some(v)
            else lookup(name)(rest)

let firstOf types = pick(types.a)(0)

let codegen c names =
    (let types = coreTypes(c)
    in
        let declared =
            declare(firstOf(types))(names)
        in
            match lookup("f2")(declared) with
                | Some(v) -> (pick(v)(0), c)
                | None -> (pick(types.b)(0), c))

let recursive loop c i acc =
    if i == 0
    then acc
    else
        loop(c)(i - 1)(acc + (match codegen(c)(["f1", "f2", "f" + Ashes.Text.fromInt(i)]) with
            | (h, _) -> diff(h)(c)(0)))

0
|> loop(calloc(1)(1))(10)
|> Ashes.IO.print
