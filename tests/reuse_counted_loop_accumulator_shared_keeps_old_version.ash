// expect: 24|6|36|6|24|36|36|9|6
import Ashes.IO
import Ashes.Text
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

let recursive fill i n t =
    if i >= n
    then t
    else
        t
        |> upsert(i % 3)("k" + Ashes.Text.fromInt(i % 3))
        |> fill(i + 1)(n)

let report a b =
    Ashes.Text.fromInt(total(a)) + "|" + Ashes.Text.fromInt(total(b))

let grownTwice base =
    (let left = fill(0)(30)(base)
    in
        let right = fill(0)(30)(base)
        in report(left)(right))

let fromList trees =
    match trees with
        | [] -> "none"
        | t :: _rest ->
            report(fill(0)(3)(t))(t)
in
    let base =
        Empty
        |> Node(1)(Empty)
        |> fill(0)(6)
    in
        let grown = fill(0)(30)(base)
        in
            let kept = (base, grown)
            in
                match kept with
                    | (b, g) ->
                        Ashes.Text.fromInt(Empty
                        |> fill(0)(24)
                        |> total) + "|" + report(b)(g) + "|" + report(base)(Empty
                        |> Node(1)(Empty)
                        |> fill(0)(24)) + "|" + grownTwice(base) + "|" + fromList([base, grown]) |> Ashes.IO.writeLine
