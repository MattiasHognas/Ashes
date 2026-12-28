// expect: j|j|j:a|j:a|a|a/j|j|j:a|j:a|a|a/a:t900/a/a|a/z/100001/1000
// A loop rebuilds its state around parts of the old one, binds the new cell with a let and
// renames it before the self call (`let b = a in loop(i + 1)(n)(b)(b :: acc)`). The readers that
// follow the cell's name to the self call stopped at the rename, so the cell took no reference to
// the parts it stores, while the back edge released them with its copy and again with the old
// state (a crash). Covered: one and two renames, the state as successor only and also consed,
// 0, 1, 2 and 100,000 rounds, read after other work.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Zero

let tx i = "t" + Ashes.Text.fromInt(i)

let recursive noise (i: Int) acc =
    if i <= 0
    then Ashes.Collection.List.length(acc)
    else noise(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive count xs (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> count(rest)(n + 1)

let show v =
    match v with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)
        | Zero -> "z"

let mks i =
    if i % 4 == 3
    then []
    else [tx(i), tx(i + 100)]

let recursive loop i n st acc =
    if i == n
    then st :: acc
    else
        match mks(i) with
            | x :: _ ->
                let a =
                    match st with
                        | Name(s) -> Jobs([s])
                        | Jobs(js) -> Two("j")(js)
                        | Two(s, js) -> Name(s)
                        | Zero -> Zero
                in
                    let b = a
                    in loop(i + 1)(n)(b)(b :: acc)
            | [] -> loop(i + 1)(n)(st)(st :: acc)

let recursive twice i n st acc =
    if i == n
    then st :: acc
    else
        match mks(i) with
            | x :: _ ->
                let a =
                    match st with
                        | Name(s) -> Jobs([s])
                        | Jobs(js) -> Two("j")(js)
                        | Two(s, js) -> Name(s)
                        | Zero -> Zero
                in
                    let b = a
                    in
                        let c = b
                        in twice(i + 1)(n)(c)(c :: acc)
            | [] -> twice(i + 1)(n)(st)(st :: acc)

let recursive only i n st =
    if i == n
    then st
    else
        let a =
            match st with
                | Name(s) -> Jobs([s])
                | Jobs(js) -> Two("j")(js)
                | Two(s, js) -> Name(s)
                | Zero -> Zero
        in
            let b = a
            in only(i + 1)(n)(b)

let line xs =
    xs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let first =
    []
    |> loop(0)(5)(Two("a")(["b"]))
    |> line

let second =
    []
    |> twice(0)(5)(Two("a")(["b"]))
    |> line

let none =
    [tx(900)]
    |> Two("a")
    |> only(0)(0)
    |> show

let one =
    [tx(900)]
    |> Two("a")
    |> only(0)(1)
    |> show

let two =
    []
    |> loop(0)(1)(Two("a")(["b"]))
    |> line

let zero =
    Zero
    |> only(0)(3)
    |> show

let many =
    0
    |> count(loop(0)(100000)(Two("a")([tx(900)]))([]))
    |> Ashes.Text.fromInt

let made = noise(1000)([])

Ashes.IO.print(first + "/" + second + "/" + none + "/" + one + "/" + two + "/" + zero + "/" + many + "/" + Ashes.Text.fromInt(made))
