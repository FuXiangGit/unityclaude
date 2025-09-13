using TMPro;
using UnityEngine;

public class ShowImage : MonoBehaviour
{

    public GameObject imgObjectMum;
    public GameObject textObjectMum;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    public void showImage()
    {
        imgObjectMum.SetActive(true);
        textObjectMum.SetActive(true);
        TextMeshProUGUI textMeshProUGUIMum = textObjectMum.GetComponent<TextMeshProUGUI>();
        textMeshProUGUIMum.text = "ÂèÂè";
        Debug.Log("ÏÔÊ¾Í¼Æ¬");
    }
}
