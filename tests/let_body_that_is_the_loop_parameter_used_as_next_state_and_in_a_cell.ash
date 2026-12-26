// expect: t900|t900|t900|t900/1t900:t901|1t900:t901|1t900:t901|1t900:t901/t900|t900|t900|t900|t900|t900/t900|t900|t900|t900|t900|t900/t900|t900|t900|t900|t900|t900/t900|t900|t900|t900|t900|t900/t900/t900|t900/t900|t900|t900/100001/1000
// A name bound to a let chain whose value is the loop's parameter (`let a = let x = tx(i) in st`)
// is the parameter, as `let a = st` is. It was taken for a value of its own: the let released a
// reference nothing had taken, and a cell took the chain's value as handed over, so the
// parameter was freed while the list still held it. Covered: a recursion and a loop, a text and
// a tuple, the chain as the next state, in the accumulator, in the exit, nested in another
// chain, in a constructor, and a join arm that aliases the parameter; 0, 1, 2 and 100,000 rounds.
type Box =
    | Box(Str)
    | Empty

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive noise (i: Int) acc =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive count xs (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let recursive names xs =
    match xs with
        | [] -> []
        | Box(a) :: rest -> a :: names(rest)
        | Empty :: rest -> "e" :: names(rest)

let show v =
    match v with
        | (k, s, js) -> Ashes.Text.fromInt(k) + s + ":" + Ashes.Text.join(",")(js)

let recursive produce i n st =
    if i == n
    then [st]
    else
        let a =
            let x = tx(i)
            in st
        in st :: produce(i + 1)(n)(a)

let recursive produceTuple i n st =
    if i == n
    then [st]
    else
        let a =
            let x = (7, "a", ["b"])
            in st
        in st :: produceTuple(i + 1)(n)(a)

let recursive both i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            let x = tx(i)
            in st
        in both(i + 1)(n)(a)(a :: acc)

let recursive direct i n st acc =
    if i == n
    then
        (let z = tx(i)
        in st) :: acc
    else
        both(i + 1)(n)(st)((let x = tx(i)
        in st) :: acc)

let recursive nested i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            let x = tx(i)
            in
                let y = tx(i + 1)
                in st
        in nested(i + 1)(n)(a)(a :: acc)

let recursive boxed i n st acc =
    if i == n
    then Box(st) :: acc
    else
        boxed(i + 1)(n)(st)(Box(let x = tx(i)
        in st) :: acc)

let recursive aliased i n st acc =
    if i == n
    then st :: acc
    else
        let nx =
            if i % 2 == 0
            then
                let a = st
                in a
            else
                let b = st
                in b
        in aliased(i + 1)(n)(nx)(nx :: acc)

let line xs = Ashes.Text.join("|")(xs)

let first =
    900
    |> tx
    |> produce(0)(3)
    |> line

let second =
    (1, tx(900), [tx(901)])
    |> produceTuple(0)(3)
    |> Ashes.Collection.List.map(show)
    |> line

let third =
    []
    |> both(0)(5)(tx(900))
    |> line

let fourth =
    []
    |> nested(0)(5)(tx(900))
    |> line

let fifth =
    []
    |> boxed(0)(5)(tx(900))
    |> names
    |> line

let sixth =
    []
    |> aliased(0)(5)(tx(900))
    |> line

let none =
    []
    |> both(0)(0)(tx(900))
    |> line

let one =
    []
    |> both(0)(1)(tx(900))
    |> line

let two =
    line(direct(0)(1)(tx(900))([])) + "|" + tx(900)

let many =
    0
    |> count(both(0)(100000)(tx(900))([]))
    |> Ashes.Text.fromInt

let made = noise(1000)([])

Ashes.IO.print(first + "/" + second + "/" + third + "/" + fourth + "/" + fifth + "/" + sixth + "/" + none + "/" + one + "/" + two + "/" + many + "/" + Ashes.Text.fromInt(made))
