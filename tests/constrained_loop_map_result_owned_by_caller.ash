// expect: x
// A recursive function constrained by a trait is called through its dictionary. Its map result
// belongs to the caller, which releases it once it has read it.
let recursive constrained remaining witness index =
    if remaining == 0
    then index
    else
        if witness == witness
        then
            index
            |> Ashes.Collection.Map.setInt(remaining)("x")
            |> constrained(remaining - 1)(witness)
        else index

let m = constrained(3)(5)(Ashes.Collection.Map.empty)

match Ashes.Collection.Map.getInt(1)(m) with
    | None -> Ashes.IO.print("none")
    | Some(s) -> Ashes.IO.print(s)
