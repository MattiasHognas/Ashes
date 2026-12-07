// expect: 4 12 6014 2000
import Ashes.Collection.Map
type Tag =
    | Red
    | Green
    | Blue

let tagOf (n: Int) =
    match n % 3 with
        | 0 -> Red
        | 1 -> Green
        | _ -> Blue

let tagCode tag =
    match tag with
        | Red -> 1
        | Green -> 2
        | Blue -> 3

let insertTwice firstKey secondKey value map =
    map
    |> Ashes.Collection.Map.setStr(firstKey)(value)
    |> Ashes.Collection.Map.setStr(secondKey)(value)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)(Ashes.Text.fromInt(n * 7919) :: acc)

let recursive keySum (keys: List(Str)) map =
    match keys with
        | [] -> 0
        | key :: rest ->
            match Ashes.Collection.Map.getStr(key)(map) with
                | None -> Ashes.IO.panic("missing " + key)
                | Some(tag) -> tagCode(tag) + keySum(rest)(map)

let recursive grow (n: Int) map =
    if n == 0
    then map
    else
        map
        |> insertTwice("k" + Ashes.Text.fromInt(n))("j" + Ashes.Text.fromInt(n))(tagOf(n))
        |> grow(n - 1)

let rebuilt (seed: Int) =
    (let old =
        Ashes.Collection.Map.setStr("a" + Ashes.Text.fromInt(seed))(tagOf(seed))(Ashes.Collection.Map.empty)
    in
        Ashes.Collection.Map.setStr("b" + Ashes.Text.fromInt(seed))(tagOf(seed + 1))(old))

let recursive carry (n: Int) map total =
    if n == 0
    then total + keySum(["k1", "j1", "k2", "j2", "k3", "j3"])(map)
    else
        let next =
            Ashes.Collection.Map.setStr("k" + Ashes.Text.fromInt(n % 3 + 1))(tagOf(n))(map)
        in carry(n - 1)(next)(total + keySum(["k1", "j1"])(next))

let fresh = rebuilt(41)

let filler = churn(1000)([])

let grown = grow(3)(Ashes.Collection.Map.empty)

let churned = churn(1000)([])

let a = keySum(["a41", "b41"])(fresh)

let b = keySum(["k1", "j1", "k2", "j2", "k3", "j3"])(grown)

let c = carry(2000)(grown)(0)

Ashes.IO.print(Ashes.Text.fromInt(a) + " " + Ashes.Text.fromInt(b) + " " + Ashes.Text.fromInt(c) + " " + Ashes.Text.fromInt(filler + churned))
