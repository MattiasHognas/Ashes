// expect: 6|3|3000|6|3|3000
import Ashes.IO
import Ashes.Text
import Ashes.Task.Parallel
type Trie =
    | Empty
    | Leaf(Int, Str, Int, Trie)
    | Node(Int, Trie, Trie)

let upsert k name =
    (let recursive go t =
        match t with
            | Empty -> Leaf(k)(name)(1)(Empty)
            | Leaf(h, n, c, next) ->
                if h == k
                then Leaf(h)(n)(c + 1)(next)
                else
                    next
                    |> go
                    |> Leaf(h)(n)(c)
            | Node(s, a, b) ->
                if k < s
                then
                    Node(s)(go(a))(b)
                else
                    b
                    |> go
                    |> Node(s)(a)
    in go)

let recursive total t =
    match t with
        | Empty -> 0
        | Leaf(_h, _n, c, next) -> c + total(next)
        | Node(_s, a, b) -> total(a) + total(b)

let recursive fillFresh i n t =
    if i >= n
    then t
    else
        t
        |> upsert(i % 3)("k" + Ashes.Text.fromInt(i % 3))
        |> fillFresh(i + 1)(n)

let recursive fill i n t =
    if i >= n
    then t
    else
        t
        |> upsert(i % 3)("k" + Ashes.Text.fromInt(i % 3))
        |> fill(i + 1)(n)

let both seed =
    let base =
        Empty
        |> Node(1)(Empty)
        |> fill(0)(3)
    in
        let grown = fill(0)(seed)(base)
        in
            let fresh =
                Empty
                |> Node(1)(Empty)
                |> fill(0)(seed * 1000)
            in
                Ashes.Text.fromInt(total(grown)) + "|" + Ashes.Text.fromInt(total(base)) + "|" + Ashes.Text.fromInt(total(fresh))
in
    [3, 3]
    |> Ashes.Task.Parallel.map(both)
    |> Ashes.Text.join("|")
    |> Ashes.IO.writeLine
