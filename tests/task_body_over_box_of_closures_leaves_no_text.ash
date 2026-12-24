// expect: 40|t0;t940t0;t9|t0;t0;t940t0;t0;t9|t0;t9t0;t90;t9940t0;t9t0;t90;t99|t1;t0;t940t1;t0;t9|t0;t940t0;t9|t1;t0;t940t1;t0;t9|t0;t0;t90;t9940t0;t0;t90;t99|t90;t9940t90;t99#t93;t10240t93;t102|t93;t10240t93;t102|t93;t10240t93;t102|h;t93;t10240h;t93;t102|t93;t10240t93;t102|t93;t10240t93;t102|t93;t10240t93;t102|t93;t10240t93;t102|t1;t1;t1040t1;t1;t10#11178
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let sf f = f(Unit)

let mk i =
    if i % 4 == 3
    then []
    else
        [i
        |> tx
        |> cl, i + 9
        |> tx
        |> cl]

let show v =
    v
    |> Ashes.Collection.List.map(sf)
    |> Ashes.Text.join(";")

type Box =
    | Box(List(Unit -> Str), Str)
    | Hollow

let bx i =
    if i % 4 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(mk(i))

let boxesOf i = [bx(i), bx(i + 1), bx(i + 2)]

let holding (st: List(Unit -> Str)) i =
    if i % 4 == 3
    then Hollow
    else
        i
        |> tx
        |> Box(cl(tx(i)) :: st)

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let shown r =
    (let k =
        []
        |> noise(40)
        |> Ashes.Collection.List.length
    in show(r) + Ashes.Text.fromInt(k) + show(r))

let runShown t =
    match Ashes.Task.run(t) with
        | Ok(r) -> shown(r)
        | Error(_) -> "e"

let none i (st: List(Unit -> Str)) =
    async(match bx(i) with
        | Box(x, s) -> []
        | Hollow -> st)

let part i (st: List(Unit -> Str)) =
    async(match bx(i) with
        | Box(x, _) -> x
        | Hollow -> st)

let bound i (st: List(Unit -> Str)) =
    async(let b = bx(i)
    in
        if i % 2 == 0
        then
            match b with
                | Box(x, s) -> cl(s) :: x
                | Hollow -> st
        else st)

let captured i (st: List(Unit -> Str)) =
    async(let b = bx(i)
    in
        (given (u: Unit) ->
            match b with
                | Box(x, s) -> show(x) + s
                | Hollow -> "h") :: st)

let waited i (st: List(Unit -> Str)) =
    async(let b = bx(i)
    in
        let _w = await Ashes.Task.sleep(0)
        in
            let c = bx(i + 1)
            in
                match (b, c) with
                    | (Box(x, _), Box(_, s)) -> cl(s) :: x
                    | _ -> st)

let handed (make: Int -> Box) i (st: List(Unit -> Str)) =
    async(match make(i) with
        | Box(x, _) -> x
        | Hollow -> st)

let listed i (st: List(Unit -> Str)) =
    async(match boxesOf(i) with
        | Box(x, _) :: Box(_, s) :: _ -> cl(s) :: x
        | _ -> st)

let over i (st: List(Unit -> Str)) =
    async(match holding(st)(i) with
        | Box(x, s) -> cl(s) :: x
        | Hollow -> st)

let recursive walk i (st: List(Unit -> Str)) =
    async(if i == 0
    then st
    else
        match bx(i) with
            | Box(x, s) ->
                match await walk(i - 1)(cl(s) :: x) with
                    | Ok(r) -> r
                    | Error(_) -> st
            | Hollow ->
                match await walk(i - 1)(st) with
                    | Ok(r) -> r
                    | Error(_) -> st)

let all i =
    Ashes.Text.join("|")([i + 90
    |> mk
    |> none(i)
    |> runShown, i + 90
    |> mk
    |> part(i)
    |> runShown, i + 90
    |> mk
    |> bound(i)
    |> runShown, i + 90
    |> mk
    |> captured(i)
    |> runShown, i + 90
    |> mk
    |> waited(i)
    |> runShown, i + 90
    |> mk
    |> handed(bx)(i)
    |> runShown, i + 90
    |> mk
    |> listed(i)
    |> runShown, i + 90
    |> mk
    |> over(i)
    |> runShown, i + 90
    |> mk
    |> walk(i)
    |> runShown])

let recursive total i acc =
    if i == 0
    then acc
    else
        total(i - 1)(acc + Ashes.Text.byteLength(all(i)))

Ashes.IO.print(all(0) + "#" + all(3) + "#" + Ashes.Text.fromInt(total(60)(0)))
