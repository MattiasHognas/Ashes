// A generic setter returns its inner recursive worker; at concrete types the worker's type copy
// owns each recursive call's result and releases it once the rebuilt parent node holds its own
// reference. The keys of a fresh list are read back after it is gone and a thousand further
// strings were allocated.
// expect: key1,key2,key3,key4,key5,key6,key7,key8,key9 9 1000
type Tree(K, V) =
    | Leaf
    | Node(Tree(K, V), K, V, Tree(K, V))

let compareKeys (left: Str) (right: Str) =
    right
    |> Ashes.Byte.fromText
    |> Ashes.Byte.compare(Ashes.Byte.fromText(left))

let setStr newKey newValue =
    (let recursive go map =
        match map with
            | Leaf -> Node(Leaf)(newKey)(newValue)(Leaf)
            | Node(left, key, value, right) ->
                let ordering = compareKeys(newKey)(key)
                in
                    if ordering == 0
                    then Node(left)(key)(newValue)(right)
                    else
                        if ordering <= -1
                        then
                            Node(go(left))(key)(value)(right)
                        else
                            right
                            |> go
                            |> Node(left)(key)(value)
    in go)

let recursive size map =
    match map with
        | Leaf -> 0
        | Node(left, _key, _value, right) -> size(left) + 1 + size(right)

let recursive keys map =
    match map with
        | Leaf -> []
        | Node(left, key, _value, right) ->
            Ashes.Collection.List.append(keys(left))(key :: keys(right))

let recursive insertAll (names: List(Str)) (tree: Tree(Str, Int)) =
    match names with
        | [] -> tree
        | name :: rest ->
            tree
            |> setStr(name)(Ashes.Text.byteLength(name))
            |> insertAll(rest)

let recursive churn (n: Int) (total: Int) =
    if n == 0
    then total
    else
        churn(n - 1)(total + Ashes.Text.byteLength("y" + Ashes.Text.fromInt(n)) - Ashes.Text.byteLength(Ashes.Text.fromInt(n)))

let build (seed: Int) =
    insertAll(Ashes.Collection.List.map(given (n: Int) -> "key" + Ashes.Text.fromInt(n + seed))([5, 3, 8, 1, 4, 7, 9, 2, 6]))(Leaf)

let tree = build(0)

let spent = churn(1000)(0)

Ashes.IO.print(Ashes.Text.join(",")(keys(tree)) + " " + Ashes.Text.fromInt(size(tree)) + " " + Ashes.Text.fromInt(spent))
